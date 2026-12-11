// Makes the Go engine safe to load into a .NET process on Linux. It sits between
// the P/Invoke calls and the engine, whose own functions are renamed to go_*.
//
// CoreCLR suspends threads for garbage collection with SIGRTMIN, and its handler
// needs a lot of stack. The Go runtime makes every signal handler in the process
// run on the alternate signal stack (SA_ONSTACK), which for .NET threads is only
// 16 KB: the handler overflows it and the process crashes.
//
// Go does that because a signal may arrive on a goroutine stack, which is even
// smaller. So this clears SA_ONSTACK again, and keeps SIGRTMIN blocked while a
// .NET thread runs Go code. The thread does not need to be suspended meanwhile,
// as it is in native code; a signal that does arrive is delivered on return.
//
// Host functions are .NET code again, which must be suspendable: the signal is
// unblocked while one runs. cgo calls them on the stack of the thread, not on a
// goroutine stack, so there is room for the handler.
//
// https://github.com/golang/go/issues/78883
// https://github.com/dotnet/runtime/issues/127320
#define _GNU_SOURCE
#include <pthread.h>
#include <signal.h>
#include <stdlib.h>
#include <time.h>

typedef char *(*host_fn)(long long fn_id, const char *args);

long long go_NodoraNewEngine(void);
void go_NodoraDestroyEngine(long long engine);
char *go_NodoraEngineRegisterFunction(long long engine, char *spec_json, long long fn_id, host_fn cb);
char *go_NodoraEngineCompile(long long engine, char *src);
char *go_NodoraEngineCompileWithSchemas(long long engine, char *src, char *schemas_json);
char *go_NodoraEngineNewEvaluator(long long engine, char *ruleset_json);
char *go_NodoraEvaluate(long long id, char *rule, char *input_json);
void go_NodoraDestroyEvaluator(long long id);
void go_NodoraFree(char *p);

#define EXPORT __attribute__((visibility("default")))

static pthread_once_t once = PTHREAD_ONCE_INIT;
static __thread int thread_ready;

// Returns 1 once SA_ONSTACK is cleared, or if there is no handler to fix.
static int clear_onstack(void) {
	struct sigaction sa;
	if (sigaction(SIGRTMIN, NULL, &sa) != 0) return 1;
	if (sa.sa_handler == SIG_DFL || sa.sa_handler == SIG_IGN) return 1;
	if (!(sa.sa_flags & SA_ONSTACK)) return 0;
	sa.sa_flags &= ~SA_ONSTACK;
	sigaction(SIGRTMIN, &sa, NULL);
	return 1;
}

static void init(void) {
	// The Go runtime sets the flag once, while it starts in the background. Clear
	// it as soon as it appears: until then, a collection could crash the process.
	const struct timespec delay = {0, 20 * 1000};
	for (int i = 0; i < 5000 && !clear_onstack(); i++) nanosleep(&delay, NULL);

	go_NodoraFree(NULL); // any call waits for the runtime to have started
	clear_onstack();
}

static sigset_t enter_go(void) {
	sigset_t set, old;
	sigemptyset(&set);
	sigaddset(&set, SIGRTMIN);
	pthread_sigmask(SIG_BLOCK, &set, &old);
	pthread_once(&once, init);

	// The first call a thread makes into Go attaches it to the runtime, which
	// unblocks the signal. Get that over with in a call that does nothing.
	if (!thread_ready) {
		go_NodoraFree(NULL);
		thread_ready = 1;
		pthread_sigmask(SIG_BLOCK, &set, NULL);
	}
	return old;
}

static void leave_go(const sigset_t *old) {
	pthread_sigmask(SIG_SETMASK, old, NULL);
}

// The engine only knows call_host, which finds the actual callback by the slot in
// the upper bits of the function id. The binding has a single callback, but may be
// loaded several times, into different AssemblyLoadContexts.
#define SLOT_SHIFT 56
#define SLOT_COUNT 64
#define FN_ID_MASK ((1LL << SLOT_SHIFT) - 1)

static host_fn callbacks[SLOT_COUNT];
static pthread_mutex_t callbacks_lock = PTHREAD_MUTEX_INITIALIZER;

// Returns the slot of cb, or -1 if there are too many.
static int callback_slot(host_fn cb) {
	int slot = -1;
	pthread_mutex_lock(&callbacks_lock);
	for (int i = 0; i < SLOT_COUNT && slot < 0; i++) {
		if (callbacks[i] == NULL) callbacks[i] = cb;
		if (callbacks[i] == cb) slot = i;
	}
	pthread_mutex_unlock(&callbacks_lock);
	return slot;
}

static char *call_host(long long fn_id, const char *args) {
	// set before the function was registered, and never changed
	host_fn cb = callbacks[fn_id >> SLOT_SHIFT];
	sigset_t set, old;
	sigemptyset(&set);
	sigaddset(&set, SIGRTMIN);
	pthread_sigmask(SIG_UNBLOCK, &set, &old);
	char *result = cb(fn_id & FN_ID_MASK, args);
	pthread_sigmask(SIG_SETMASK, &old, NULL);
	return result;
}

EXPORT long long NodoraNewEngine(void) {
	sigset_t old = enter_go();
	long long result = go_NodoraNewEngine();
	leave_go(&old);
	return result;
}

EXPORT void NodoraDestroyEngine(long long engine) {
	sigset_t old = enter_go();
	go_NodoraDestroyEngine(engine);
	leave_go(&old);
}

EXPORT char *NodoraEngineRegisterFunction(long long engine, char *spec_json, long long fn_id, host_fn cb) {
	int slot = cb == NULL ? -1 : callback_slot(cb);
	if (slot < 0 || (fn_id & ~FN_ID_MASK) != 0) return NULL;
	fn_id |= (long long)slot << SLOT_SHIFT;

	sigset_t old = enter_go();
	char *result = go_NodoraEngineRegisterFunction(engine, spec_json, fn_id, call_host);
	leave_go(&old);
	return result;
}

EXPORT char *NodoraEngineCompile(long long engine, char *src) {
	sigset_t old = enter_go();
	char *result = go_NodoraEngineCompile(engine, src);
	leave_go(&old);
	return result;
}

EXPORT char *NodoraEngineCompileWithSchemas(long long engine, char *src, char *schemas_json) {
	sigset_t old = enter_go();
	char *result = go_NodoraEngineCompileWithSchemas(engine, src, schemas_json);
	leave_go(&old);
	return result;
}

EXPORT char *NodoraEngineNewEvaluator(long long engine, char *ruleset_json) {
	sigset_t old = enter_go();
	char *result = go_NodoraEngineNewEvaluator(engine, ruleset_json);
	leave_go(&old);
	return result;
}

EXPORT char *NodoraEvaluate(long long id, char *rule, char *input_json) {
	sigset_t old = enter_go();
	char *result = go_NodoraEvaluate(id, rule, input_json);
	leave_go(&old);
	return result;
}

EXPORT void NodoraDestroyEvaluator(long long id) {
	sigset_t old = enter_go();
	go_NodoraDestroyEvaluator(id);
	leave_go(&old);
}

// results are allocated with malloc, so there is no need to enter Go
EXPORT void *NodoraAlloc(long long size) {
	return size <= 0 ? NULL : malloc((size_t)size);
}

EXPORT void NodoraFree(char *p) {
	free(p);
}
