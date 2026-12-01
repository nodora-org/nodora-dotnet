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
// https://github.com/golang/go/issues/78883
// https://github.com/dotnet/runtime/issues/127320
#define _GNU_SOURCE
#include <pthread.h>
#include <signal.h>
#include <stdlib.h>
#include <time.h>

char *go_NodoraCompile(char *src);
char *go_NodoraNewEvaluator(char *ruleset_json);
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

EXPORT char *NodoraCompile(char *src) {
	sigset_t old = enter_go();
	char *result = go_NodoraCompile(src);
	leave_go(&old);
	return result;
}

EXPORT char *NodoraNewEvaluator(char *ruleset_json) {
	sigset_t old = enter_go();
	char *result = go_NodoraNewEvaluator(ruleset_json);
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
EXPORT void NodoraFree(char *p) {
	free(p);
}
