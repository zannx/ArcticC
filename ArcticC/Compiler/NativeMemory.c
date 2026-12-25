/* SPDX-License-Identifier: MIT
 * Copyright (c) 2020 Žan Luka Artič
 * See LICENSES/MIT.txt for the license text. */

/* Hosted native heap. Collection runs only at safe points emitted by CEmitter. */

#define AC_HEAP_MIN_THRESHOLD ((size_t)256 * 1024)

struct AcAllocation {
    AcAllocation *next;
    AcAllocation *pending;
    size_t bytes;
    AcHeapKind kind;
    int marked;
    _Alignas(max_align_t) unsigned char storage[];
};

static AC_TLS AcAllocation *ac_heap_allocations;
static AC_TLS AcAllocation *ac_gc_pending;
static AC_TLS AcRootFrame *ac_gc_roots;
static AC_TLS size_t ac_heap_bytes;
static AC_TLS size_t ac_heap_threshold = AC_HEAP_MIN_THRESHOLD;
static AC_TLS int ac_gc_collection_due;

static void *ac_heap_allocate(size_t size, AcHeapKind kind, AcSpan span)
{
    AcAllocation *allocation;
    size_t bytes;

    if (size == 0)
        size = 1;
    if (size > SIZE_MAX - sizeof(*allocation))
        ac_fail(span, "Runtime allocation is too large.");
    bytes = sizeof(*allocation) + size;
    if (bytes > SIZE_MAX - ac_heap_bytes)
        ac_fail(span, "Runtime storage is too large.");

    allocation = (AcAllocation *)calloc(1, bytes);
    if (allocation == NULL)
        ac_fail(span, "Out of memory.");
    allocation->kind = kind;
    allocation->bytes = bytes;
    allocation->next = ac_heap_allocations;
    ac_heap_allocations = allocation;
    ac_heap_bytes += bytes;
    ac_gc_collection_due = ac_heap_bytes >= ac_heap_threshold;
    return allocation->storage;
}

static AcAllocation *ac_heap_owner(void *payload)
{
    return (AcAllocation *)((unsigned char *)payload - offsetof(AcAllocation, storage));
}

static void ac_heap_account_resize(void *owner, size_t old_bytes, size_t new_bytes, AcSpan span)
{
    AcAllocation *allocation = ac_heap_owner(owner);
    size_t difference;

    if (new_bytes >= old_bytes) {
        difference = new_bytes - old_bytes;
        if (difference > SIZE_MAX - ac_heap_bytes)
            ac_fail(span, "Runtime storage is too large.");
        allocation->bytes += difference;
        ac_heap_bytes += difference;
    } else {
        difference = old_bytes - new_bytes;
        allocation->bytes -= difference;
        ac_heap_bytes -= difference;
    }
    ac_gc_collection_due = ac_heap_bytes >= ac_heap_threshold;
}

static void ac_heap_release(AcAllocation *allocation)
{
    if (allocation->kind == AC_HEAP_LIST)
        ac_list_dispose((AcList *)allocation->storage);
    else if (allocation->kind == AC_HEAP_DICT)
        ac_dict_dispose((AcDict *)allocation->storage);
    free(allocation);
}

static void ac_heap_dispose(void)
{
    while (ac_heap_allocations != NULL) {
        AcAllocation *allocation = ac_heap_allocations;
        ac_heap_allocations = allocation->next;
        ac_heap_release(allocation);
    }
    ac_gc_pending = NULL;
    ac_gc_roots = NULL;
    ac_heap_bytes = 0;
    ac_heap_threshold = AC_HEAP_MIN_THRESHOLD;
    ac_gc_collection_due = 0;
}

static void ac_gc_mark(AcValue value)
{
    AcAllocation *allocation = value.allocation;
    if (allocation == NULL || allocation->marked)
        return;
    allocation->marked = 1;
    allocation->pending = ac_gc_pending;
    ac_gc_pending = allocation;
}

static void ac_gc_mark_scope(AcScope *scope)
{
    for (; scope != NULL; scope = scope->parent) {
        size_t index;
        for (index = 0; index < scope->variable_count; index++)
            ac_gc_mark(scope->variables[index].value);
    }
}

static void ac_gc_trace(void)
{
    while (ac_gc_pending != NULL) {
        AcAllocation *allocation = ac_gc_pending;
        size_t index;

        ac_gc_pending = allocation->pending;
        allocation->pending = NULL;
        switch (allocation->kind) {
        case AC_HEAP_ARRAY: {
            AcArray *array = (AcArray *)allocation->storage;
            for (index = 0; index < array->count; index++)
                ac_gc_mark(array->values[index]);
            break;
        }
        case AC_HEAP_OBJECT: {
            AcObject *object = (AcObject *)allocation->storage;
            for (index = 0; index < object->field_count; index++)
                ac_gc_mark(object->fields[index]);
            break;
        }
        case AC_HEAP_LIST:
            ac_list_trace((AcList *)allocation->storage);
            break;
        case AC_HEAP_DICT:
            ac_dict_trace((AcDict *)allocation->storage);
            break;
        case AC_HEAP_TEXT:
            break;
        }
    }
}

static void ac_gc_collect(void)
{
    AcRootFrame *frame;
    AcAllocation **link;
    size_t index;

    for (frame = ac_gc_roots; frame != NULL; frame = frame->previous) {
        ac_gc_mark_scope(frame->scope);
        for (index = 0; index < frame->slot_count; index++)
            ac_gc_mark(frame->slots[index]);
    }
    for (index = 0; index < ac_module_count; index++)
        ac_gc_mark_scope(&ac_modules[index]->scope);
    if (ac_command_arguments != NULL)
        ac_gc_mark(ac_array_value(ac_command_arguments));
    ac_gc_trace();

    link = &ac_heap_allocations;
    while (*link != NULL) {
        AcAllocation *allocation = *link;
        if (allocation->marked) {
            allocation->marked = 0;
            link = &allocation->next;
        } else {
            *link = allocation->next;
            ac_heap_bytes -= allocation->bytes;
            ac_heap_release(allocation);
        }
    }

    ac_heap_threshold = ac_heap_bytes > SIZE_MAX / 2 ? SIZE_MAX : ac_heap_bytes * 2;
    if (ac_heap_threshold < AC_HEAP_MIN_THRESHOLD)
        ac_heap_threshold = AC_HEAP_MIN_THRESHOLD;
    ac_gc_collection_due = ac_heap_bytes >= ac_heap_threshold;
}

AC_API void ac_gc_enter(AcRootFrame *frame, AcScope *scope, AcValue *slots, size_t slot_count)
{
    frame->previous = ac_gc_roots;
    frame->scope = scope;
    frame->slots = slots;
    frame->slot_count = slot_count;
    ac_gc_roots = frame;
}

AC_API AcFlow ac_gc_leave(AcRootFrame *frame, AcFlow flow)
{
    ac_gc_roots = frame->previous;
    return flow;
}

AC_API_INLINE void ac_gc_safepoint(AcRootFrame *frame)
{
    if (frame->slot_count != 0)
        memset(frame->slots, 0, frame->slot_count * sizeof(*frame->slots));
    if (ac_gc_collection_due)
        ac_gc_collect();
}
