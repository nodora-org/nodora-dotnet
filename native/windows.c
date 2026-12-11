// Makes the Go engine safe to call from .NET on Windows. It sits between the
// P/Invoke calls and the engine, whose own functions are renamed to go_*.
//
// To suspend a thread for garbage collection, .NET 9+ interrupts it with a special
// user APC (Windows 11 and Server 2022+). One sent while the thread runs .NET code
// may arrive after it entered Go, while it runs on a goroutine stack. .NET finds
// nothing to suspend, and Windows then refuses to resume the thread on that stack:
// the process ends with STATUS_INVALID_PARAMETER.
//
// So .NET threads never run Go code. Every .NET thread has its own native threads
// that make its calls into the engine, one per level of nesting, while it waits.
// Host functions are .NET code again: they are run by the waiting thread.
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

typedef char *(*host_fn)(long long fn_id, const char *args);

long long go_NodoraNewEngine(void);
void go_NodoraDestroyEngine(long long engine);
char *go_NodoraEngineRegisterFunction(long long engine, char *spec_json, long long fn_id, host_fn cb);
char *go_NodoraEngineCompile(long long engine, char *src);
char *go_NodoraEngineCompileWithSchemas(long long engine, char *src, char *schemas_json);
char *go_NodoraEngineNewEvaluator(long long engine, char *ruleset_json);
char *go_NodoraEvaluate(long long id, char *rule, char *input_json);
void go_NodoraDestroyEvaluator(long long id);

// A call into the engine
enum op { NEW_ENGINE, DESTROY_ENGINE, REGISTER, COMPILE, COMPILE_WITH_SCHEMAS, NEW_EVALUATOR, EVALUATE, DESTROY_EVALUATOR };

struct call {
	enum op op;
	long long id, fn_id;
	char *a, *b;
	long long result_id;
	char *result;
};

static char *call_host(long long fn_id, const char *args);

static void execute(struct call *c) {
	switch (c->op) {
	case NEW_ENGINE: c->result_id = go_NodoraNewEngine(); break;
	case DESTROY_ENGINE: go_NodoraDestroyEngine(c->id); break;
	case REGISTER: c->result = go_NodoraEngineRegisterFunction(c->id, c->a, c->fn_id, call_host); break;
	case COMPILE: c->result = go_NodoraEngineCompile(c->id, c->a); break;
	case COMPILE_WITH_SCHEMAS: c->result = go_NodoraEngineCompileWithSchemas(c->id, c->a, c->b); break;
	case NEW_EVALUATOR: c->result = go_NodoraEngineNewEvaluator(c->id, c->a); break;
	case EVALUATE: c->result = go_NodoraEvaluate(c->id, c->a, c->b); break;
	case DESTROY_EVALUATOR: go_NodoraDestroyEvaluator(c->id); break;
	}
}

// A native thread that makes the calls of one .NET thread, at one level of nesting.
// The two threads take turns: one runs while the other waits for its event.
enum state { RUN, HOST_CALL, DONE, EXIT };

struct worker {
	HANDLE to_worker, to_caller; // auto-reset events
	enum state state;
	struct call *call;
	host_fn host;
	long long host_fn_id;
	const char *host_args;
	char *host_result;
	struct worker *next; // the next level of nesting
};

// The .NET thread's workers, and how many of them are in use
struct caller {
	struct worker *workers;
	int depth;
};

static INIT_ONCE init_once = INIT_ONCE_STATIC_INIT;
static DWORD caller_slot; // FLS: struct caller *, freed when the thread exits
static DWORD worker_slot; // TLS: the struct worker * of a worker thread

static DWORD WINAPI worker_main(void *arg) {
	struct worker *w = arg;
	TlsSetValue(worker_slot, w);
	for (;;) {
		WaitForSingleObject(w->to_worker, INFINITE);
		if (w->state == EXIT) break;
		execute(w->call);
		w->state = DONE;
		SetEvent(w->to_caller);
	}
	CloseHandle(w->to_worker);
	CloseHandle(w->to_caller);
	free(w);
	return 0;
}

static struct worker *new_worker(void) {
	struct worker *w = calloc(1, sizeof *w);
	if (w == NULL) return NULL;
	w->to_worker = CreateEventW(NULL, FALSE, FALSE, NULL);
	w->to_caller = CreateEventW(NULL, FALSE, FALSE, NULL);
	HANDLE thread = w->to_worker && w->to_caller ? CreateThread(NULL, 0, worker_main, w, 0, NULL) : NULL;
	if (thread == NULL) {
		if (w->to_worker) CloseHandle(w->to_worker);
		if (w->to_caller) CloseHandle(w->to_caller);
		free(w);
		return NULL;
	}
	CloseHandle(thread);
	return w;
}

// Called when a .NET thread exits: its workers exit too.
static void WINAPI release_caller(void *arg) {
	struct caller *c = arg;
	if (c == NULL) return;
	for (struct worker *w = c->workers, *next; w != NULL; w = next) {
		next = w->next;
		w->state = EXIT;
		SetEvent(w->to_worker);
	}
	free(c);
}

static BOOL CALLBACK init(PINIT_ONCE once, void *param, void **context) {
	caller_slot = FlsAlloc(release_caller);
	worker_slot = TlsAlloc();
	return caller_slot != FLS_OUT_OF_INDEXES && worker_slot != TLS_OUT_OF_INDEXES;
}

// Returns the worker for the next level of nesting, or NULL if there is none.
static struct worker *enter(struct caller **out) {
	if (!InitOnceExecuteOnce(&init_once, init, NULL, NULL)) return NULL;

	struct caller *c = FlsGetValue(caller_slot);
	if (c == NULL) {
		c = calloc(1, sizeof *c);
		if (c == NULL || !FlsSetValue(caller_slot, c)) {
			free(c);
			return NULL;
		}
	}

	struct worker **w = &c->workers;
	for (int i = 0; i < c->depth; i++) w = &(*w)->next;
	if (*w == NULL && (*w = new_worker()) == NULL) return NULL;

	c->depth++;
	*out = c;
	return *w;
}

static void run(struct call *call) {
	struct caller *c;
	struct worker *w = enter(&c);
	if (w == NULL) {
		// Out of resources: better to risk the crash than to fail every call.
		execute(call);
		return;
	}

	w->call = call;
	w->state = RUN;
	SetEvent(w->to_worker);
	for (;;) {
		WaitForSingleObject(w->to_caller, INFINITE);
		if (w->state == DONE) break;
		w->host_result = w->host(w->host_fn_id, w->host_args);
		SetEvent(w->to_worker);
	}
	c->depth--;
}

// The engine only knows call_host, which finds the actual callback by the slot in
// the upper bits of the function id. The binding has a single callback, but may be
// loaded several times, into different AssemblyLoadContexts.
#define SLOT_SHIFT 56
#define SLOT_COUNT 64
#define FN_ID_MASK ((1LL << SLOT_SHIFT) - 1)

static host_fn callbacks[SLOT_COUNT];
static SRWLOCK callbacks_lock = SRWLOCK_INIT;

// Returns the slot of cb, or -1 if there are too many.
static int callback_slot(host_fn cb) {
	int slot = -1;
	AcquireSRWLockExclusive(&callbacks_lock);
	for (int i = 0; i < SLOT_COUNT && slot < 0; i++) {
		if (callbacks[i] == NULL) callbacks[i] = cb;
		if (callbacks[i] == cb) slot = i;
	}
	ReleaseSRWLockExclusive(&callbacks_lock);
	return slot;
}

static char *error_response(const char *message) {
	size_t size = strlen(message) + 16;
	char *response = malloc(size);
	if (response != NULL) snprintf(response, size, "{\"error\":\"%s\"}", message);
	return response;
}

// Called by the engine on a worker thread: the waiting .NET thread runs cb.
static char *call_host(long long fn_id, const char *args) {
	// set before the function was registered, and never changed
	host_fn cb = callbacks[fn_id >> SLOT_SHIFT];
	// only called on worker threads, which exist once init() has run
	struct worker *w = TlsGetValue(worker_slot);
	if (w == NULL || w->state != RUN) {
		// The engine calls functions on the thread that called it, so this is
		// a call that run() did not make.
		return error_response("host function called on an unexpected thread");
	}

	w->host = cb;
	w->host_fn_id = fn_id & FN_ID_MASK;
	w->host_args = args;
	w->state = HOST_CALL;
	SetEvent(w->to_caller);
	WaitForSingleObject(w->to_worker, INFINITE);
	w->state = RUN;
	return w->host_result;
}

long long NodoraNewEngine(void) {
	struct call c = {.op = NEW_ENGINE};
	run(&c);
	return c.result_id;
}

void NodoraDestroyEngine(long long engine) {
	struct call c = {.op = DESTROY_ENGINE, .id = engine};
	run(&c);
}

char *NodoraEngineRegisterFunction(long long engine, char *spec_json, long long fn_id, host_fn cb) {
	int slot = cb == NULL ? -1 : callback_slot(cb);
	if (slot < 0 || (fn_id & ~FN_ID_MASK) != 0) return NULL;

	struct call c = {.op = REGISTER, .id = engine, .a = spec_json, .fn_id = fn_id | (long long)slot << SLOT_SHIFT};
	run(&c);
	return c.result;
}

char *NodoraEngineCompile(long long engine, char *src) {
	struct call c = {.op = COMPILE, .id = engine, .a = src};
	run(&c);
	return c.result;
}

char *NodoraEngineCompileWithSchemas(long long engine, char *src, char *schemas_json) {
	struct call c = {.op = COMPILE_WITH_SCHEMAS, .id = engine, .a = src, .b = schemas_json};
	run(&c);
	return c.result;
}

char *NodoraEngineNewEvaluator(long long engine, char *ruleset_json) {
	struct call c = {.op = NEW_EVALUATOR, .id = engine, .a = ruleset_json};
	run(&c);
	return c.result;
}

char *NodoraEvaluate(long long id, char *rule, char *input_json) {
	struct call c = {.op = EVALUATE, .id = id, .a = rule, .b = input_json};
	run(&c);
	return c.result;
}

void NodoraDestroyEvaluator(long long id) {
	struct call c = {.op = DESTROY_EVALUATOR, .id = id};
	run(&c);
}

// results are allocated with malloc, so there is no need to enter Go
void *NodoraAlloc(long long size) {
	return size <= 0 ? NULL : malloc((size_t)size);
}

void NodoraFree(char *p) {
	free(p);
}
