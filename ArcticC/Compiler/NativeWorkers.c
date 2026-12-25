/* SPDX-License-Identifier: MIT
 * Copyright (c) 2020 Žan Luka Artič
 * See LICENSES/MIT.txt for the license text. */

/* The entry thread alone owns the handle table. Each job has a private
 * interpreter heap, and the two thread boundaries copy text out of that heap. */
#ifdef _WIN32
#include <process.h>
#else
#include <pthread.h>
#endif

#define AC_WORKER_LIMIT 32
typedef struct {
    int id;
    atomic_int done;
#ifdef _WIN32
    HANDLE thread;
#else
    pthread_t thread;
#endif
    AcScope scope;
    AcCallable callable;
    AcSpan span;
    AcValue argument;
    AcValue result;
} AcWorker;

static AcWorker ac_jobs[AC_WORKER_LIMIT];
static int ac_next_job;

static AcValue ac_worker_copy(AcValue value, AcSpan span)
{
    if (value.kind == AC_VALUE_TEXT) {
        size_t length = value.as.text.length;
        if (length == SIZE_MAX)
            ac_fail(span, "Worker text is too large.");
        char *copy = (char *)malloc(length + 1);
        if (!copy)
            ac_fail(span, "Out of memory copying worker text.");
        if (length)
            memcpy(copy, value.as.text.bytes, length);
        copy[length] = '\0';
        return ac_text(copy, length, value.as.text.is_char);
    }
    if (value.kind != AC_VALUE_NUMBER && value.kind != AC_VALUE_BOOL && value.kind != AC_VALUE_NULL)
        ac_fail(span, "Worker arguments and results must be scalar values.");
    value.allocation = NULL;
    return value;
}

#ifdef _WIN32
static unsigned __stdcall ac_worker_execute(void *data)
#else
static void *ac_worker_execute(void *data)
#endif
{
    AcWorker *job = (AcWorker *)data;
    ac_initialize_arguments(0, NULL);
    AcValue result = ac_invoke(job->callable, &job->argument, 0, job->span);
    job->result = ac_worker_copy(result, job->span);
    if (job->argument.kind == AC_VALUE_TEXT)
        free((void *)job->argument.as.text.bytes);
    ac_scope_dispose(&job->scope);
    ac_runtime_cleanup();
    atomic_store_explicit(&job->done, 1, memory_order_release);
    return 0;
}

static AcValue ac_worker_join(AcWorker *job)
{
#ifdef _WIN32
    if (WaitForSingleObject(job->thread, INFINITE) != WAIT_OBJECT_0)
        ac_fail(job->span, "Failed to join worker.");
    CloseHandle(job->thread);
#else
    if (pthread_join(job->thread, NULL) != 0)
        ac_fail(job->span, "Failed to join worker.");
#endif
    AcValue result = job->result;
    if (result.kind == AC_VALUE_TEXT) {
        AcText text = result.as.text;
        result = ac_copy_input_text(text.bytes, text.length, job->span);
        result.as.text.is_char = text.is_char;
        free((void *)text.bytes);
    }
    job->id = 0;
    return result;
}

static void ac_workers_finish(void)
{
    for (size_t i = 0; i < AC_WORKER_LIMIT; ++i)
        if (ac_jobs[i].id)
            (void)ac_worker_join(&ac_jobs[i]);
}

static AcValue ac_worker_spawn(AcWorker *job, AcText name, AcValue argument, AcSpan span)
{
    AcScope *source = ac_entry_scope;
    size_t index = 0;
    for (; index < source->function_count; ++index) {
        const char *candidate = source->functions[index].name;
        if (strlen(candidate) == name.length && memcmp(candidate, name.bytes, name.length) == 0)
            break;
    }
    if (index == source->function_count || source->functions[index].parameter_count != 1)
        ac_fail(span, "Expected a top-level worker function with one parameter.");

    // Metadata and code have static storage. The declaration tables can grow
    // after spawn, so snapshot them and rebind all closures before starting.
    AcScope *scope = &job->scope;
    ac_scope_init(scope, NULL, 0, span);
    size_t bytes = source->function_count * sizeof(AcFunction);
    scope->functions = (AcFunction *)malloc(bytes);
    if (scope->functions == NULL)
        ac_fail(span, "Out of memory copying worker functions.");
    memcpy(scope->functions, source->functions, bytes);
    scope->function_capacity = scope->function_count = source->function_count;
    for (size_t i = 0; i < scope->function_count; ++i)
        scope->functions[i].closure = scope;
    if (source->type_count) {
        bytes = source->type_count * sizeof(AcType);
        scope->types = (AcType *)malloc(bytes);
        if (scope->types == NULL)
            ac_fail(span, "Out of memory copying worker types.");
        memcpy(scope->types, source->types, bytes);
        scope->type_capacity = scope->type_count = source->type_count;
    }
    AcFunction *target = &scope->functions[index];
    job->callable = (AcCallable){ AC_CALL_USER, target, NULL, target->name, 1, NULL };
    job->argument = ac_worker_copy(argument, span);
    job->span = span;
    job->id = ++ac_next_job;
    atomic_init(&job->done, 0);
#ifdef _WIN32
    job->thread = (HANDLE)_beginthreadex(NULL, 0, ac_worker_execute, job, 0, NULL);
    if (job->thread == NULL)
#else
    if (pthread_create(&job->thread, NULL, ac_worker_execute, job) != 0)
#endif
        ac_fail(span, "Failed to start worker.");
    return ac_int(job->id);
}

static AcValue ac_worker_operation(const char *name, AcArray *args, AcSpan span)
{
    if (ac_entry_scope == NULL)
        ac_fail(span, "Workers require the main hosted program.");
    if (strcmp(name, "async.spawn") == 0) {
        ac_std_arity(name, args, 2, span);
        AcText function = ac_require_string(args->values[0], name, 1, span);
        for (size_t i = 0; i < AC_WORKER_LIMIT; ++i)
            if (ac_jobs[i].id == 0 && ac_next_job < INT_MAX)
                return ac_worker_spawn(&ac_jobs[i], function, args->values[1], span);
        ac_fail(span, "Worker limit reached. Join outstanding jobs first.");
    }
    ac_std_arity(name, args, 1, span);
    int id = ac_std_integer(args->values[0], name, 1, INT_MAX, span);
    for (size_t i = 0; i < AC_WORKER_LIMIT; ++i) {
        AcWorker *job = &ac_jobs[i];
        if (job->id != id)
            continue;
        if (strcmp(name, "async.isDone") == 0)
            return ac_bool(atomic_load_explicit(&job->done, memory_order_acquire));
        return ac_worker_join(job);
    }
    ac_fail(span, "Unknown or already joined worker.");
}
