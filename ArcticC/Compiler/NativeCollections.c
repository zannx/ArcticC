/* SPDX-License-Identifier: MIT
 * Copyright (c) 2020 Žan Luka Artič
 * See LICENSES/MIT.txt for the license text. */

/* Native mutable collection support. Concatenated after NativeRuntime.c. */

#define AC_COLLECTION_INITIAL_CAPACITY ((size_t)8)
#define AC_DICT_EMPTY ((unsigned char)0)
#define AC_DICT_OCCUPIED ((unsigned char)1)
#define AC_DICT_DELETED ((unsigned char)2)

struct AcList {
    AcValue *values;
    size_t count;
    size_t capacity;
};

/* Borrowed only for a read-only loop with no calls, allocations or resizes.
 * The owning variable remains a GC root throughout the loop. */
typedef struct {
    const AcValue *values;
    int32_t count;
} AcIntegerSequence;

static inline int ac_integer_sequence(const AcVariable *variable, AcIntegerSequence *sequence)
{
    if (variable->name == NULL)
        return 0;
    const AcValue *value = &variable->value;
    size_t count;
    if (value->kind == AC_VALUE_ARRAY && value->as.array != NULL) {
        sequence->values = value->as.array->values;
        count = value->as.array->count;
    } else if (value->kind == AC_VALUE_LIST && value->as.list != NULL) {
        sequence->values = value->as.list->values;
        count = value->as.list->count;
    } else {
        return 0;
    }
    if (count > INT32_MAX)
        return 0;
    sequence->count = (int32_t)count;
    return 1;
}

typedef struct {
    uint64_t hash;
    AcValue key;
    AcValue value;
    unsigned char state;
} AcDictEntry;

struct AcDict {
    AcDictEntry *entries;
    size_t count;
    size_t occupied;
    size_t capacity;
};

static AcList *ac_require_list(AcValue value, AcSpan span)
{
    if (value.kind != AC_VALUE_LIST || value.as.list == NULL)
        ac_fail(span, "List operation requires a list.");
    return value.as.list;
}

static AcDict *ac_require_dict(AcValue value, AcSpan span)
{
    if (value.kind != AC_VALUE_DICT || value.as.dict == NULL)
        ac_fail(span, "Dictionary operation requires a dictionary.");
    return value.as.dict;
}

static void ac_require_dict_key(
    AcValue value,
    const char **bytes,
    size_t *length,
    AcSpan span)
{
    if (value.kind != AC_VALUE_TEXT || value.as.text.is_char)
        ac_fail(span, "Dictionary keys must be strings.");
    if (value.as.text.length != 0 && value.as.text.bytes == NULL)
        ac_fail(span, "Dictionary key is an invalid string.");
    *bytes = value.as.text.bytes;
    *length = value.as.text.length;
}

static size_t ac_list_index(AcValue value, size_t length, AcSpan span)
{
    long double number;
    size_t index;

    if (value.kind != AC_VALUE_NUMBER)
        ac_fail(span, "List index must be a whole number.");
    number = ac_number_value(&value);
    if (!isfinite(number) || truncl(number) != number)
        ac_fail(span, "List index must be a whole number.");
    if (number < 0.0L || number > (long double)SIZE_MAX)
        ac_fail(span, "List index is out of bounds for length %zu.", length);
    index = (size_t)number;
    if (index >= length)
        ac_fail(span, "List index is out of bounds for length %zu.", length);
    return index;
}

static size_t ac_collection_bytes(size_t count, size_t item_size, AcSpan span)
{
    if (item_size != 0 && count > SIZE_MAX / item_size)
        ac_fail(span, "Collection storage is too large.");
    return count * item_size;
}

static void ac_list_reserve(AcList *list, size_t required, AcSpan span)
{
    size_t capacity;
    size_t old_bytes;
    size_t new_bytes;
    AcValue *grown;

    if (required <= list->capacity)
        return;
    capacity = list->capacity == 0 ? AC_COLLECTION_INITIAL_CAPACITY : list->capacity;
    while (capacity < required) {
        if (capacity > SIZE_MAX / 2)
            ac_fail(span, "List is too large.");
        capacity *= 2;
    }

    old_bytes = ac_collection_bytes(list->capacity, sizeof(*list->values), span);
    new_bytes = ac_collection_bytes(capacity, sizeof(*list->values), span);
    ac_heap_account_resize(list, old_bytes, new_bytes, span);
    grown = (AcValue *)realloc(list->values, new_bytes);
    if (grown == NULL)
        ac_fail(span, "Out of memory while growing a list.");
    list->values = grown;
    list->capacity = capacity;
}

static uint64_t ac_dict_hash(const char *bytes, size_t length)
{
    uint64_t hash = UINT64_C(14695981039346656037);
    size_t index;

    for (index = 0; index < length; index++) {
        hash ^= (unsigned char)bytes[index];
        hash *= UINT64_C(1099511628211);
    }
    return hash;
}

static int ac_dict_key_equal(AcValue value, const char *bytes, size_t length)
{
    if (value.kind != AC_VALUE_TEXT || value.as.text.is_char ||
        value.as.text.length != length)
        return 0;
    if (length == 0)
        return 1;
    if (value.as.text.bytes == NULL || bytes == NULL)
        return 0;
    return memcmp(value.as.text.bytes, bytes, length) == 0;
}

static AcDictEntry *ac_dict_probe(
    AcDict *dict,
    const char *key_bytes,
    size_t key_length,
    uint64_t hash,
    int *found,
    AcSpan span)
{
    size_t mask;
    size_t index;
    size_t deleted = SIZE_MAX;
    size_t probes;

    if (dict->capacity == 0 || dict->entries == NULL)
        ac_fail(span, "Invalid dictionary storage.");
    mask = dict->capacity - 1;
    index = (size_t)hash & mask;
    for (probes = 0; probes < dict->capacity; probes++) {
        AcDictEntry *entry = &dict->entries[index];
        if (entry->state == AC_DICT_EMPTY) {
            *found = 0;
            return &dict->entries[deleted == SIZE_MAX ? index : deleted];
        }
        if (entry->state == AC_DICT_OCCUPIED && entry->hash == hash &&
            ac_dict_key_equal(entry->key, key_bytes, key_length)) {
            *found = 1;
            return entry;
        }
        if (entry->state == AC_DICT_DELETED && deleted == SIZE_MAX)
            deleted = index;
        index = (index + 1) & mask;
    }

    if (deleted != SIZE_MAX) {
        *found = 0;
        return &dict->entries[deleted];
    }
    ac_fail(span, "Dictionary storage is full.");
}

static void ac_dict_rehash(AcDict *dict, size_t capacity, AcSpan span)
{
    AcDictEntry *old_entries = dict->entries;
    size_t old_capacity = dict->capacity;
    size_t old_bytes = ac_collection_bytes(old_capacity, sizeof(*old_entries), span);
    size_t new_bytes = ac_collection_bytes(capacity, sizeof(*old_entries), span);
    size_t temporary_bytes;
    AcDictEntry *entries;
    size_t index;

    if (capacity < AC_COLLECTION_INITIAL_CAPACITY || (capacity & (capacity - 1)) != 0)
        ac_fail(span, "Invalid dictionary capacity.");
    if (old_bytes > SIZE_MAX - new_bytes)
        ac_fail(span, "Dictionary storage is too large.");
    temporary_bytes = old_bytes + new_bytes;
    ac_heap_account_resize(dict, old_bytes, temporary_bytes, span);
    entries = (AcDictEntry *)calloc(capacity, sizeof(*entries));
    if (entries == NULL)
        ac_fail(span, "Out of memory while growing a dictionary.");

    dict->entries = entries;
    dict->capacity = capacity;
    dict->occupied = 0;
    for (index = 0; index < old_capacity; index++) {
        AcDictEntry *old = &old_entries[index];
        if (old->state == AC_DICT_OCCUPIED) {
            int found;
            AcDictEntry *destination = ac_dict_probe(
                dict,
                old->key.as.text.bytes,
                old->key.as.text.length,
                old->hash,
                &found,
                span);
            destination->hash = old->hash;
            destination->key = old->key;
            destination->value = old->value;
            destination->state = AC_DICT_OCCUPIED;
            dict->occupied++;
        }
    }

    free(old_entries);
    ac_heap_account_resize(dict, temporary_bytes, new_bytes, span);
}

static void ac_dict_prepare_insert(AcDict *dict, AcSpan span)
{
    size_t limit;
    size_t next;

    if (dict->capacity == 0) {
        ac_dict_rehash(dict, AC_COLLECTION_INITIAL_CAPACITY, span);
        return;
    }

    limit = dict->capacity - dict->capacity / 4;
    if (dict->occupied + 1 <= limit)
        return;
    if (dict->occupied > dict->count && dict->count + 1 <= limit) {
        ac_dict_rehash(dict, dict->capacity, span);
        return;
    }
    if (dict->capacity > SIZE_MAX / 2)
        ac_fail(span, "Dictionary is too large.");
    next = dict->capacity * 2;
    (void)ac_collection_bytes(next, sizeof(*dict->entries), span);
    ac_dict_rehash(dict, next, span);
}

static AcDictEntry *ac_dict_find(
    AcDict *dict,
    const char *key_bytes,
    size_t key_length,
    uint64_t hash,
    AcSpan span)
{
    int found;
    AcDictEntry *entry;

    if (dict->capacity == 0)
        return NULL;
    entry = ac_dict_probe(dict, key_bytes, key_length, hash, &found, span);
    return found ? entry : NULL;
}

static void ac_dict_set(AcDict *dict, AcValue key_value, AcValue value, AcSpan span)
{
    const char *key_bytes;
    size_t key_length;
    uint64_t hash;
    AcDictEntry *entry;
    int found;

    ac_require_dict_key(key_value, &key_bytes, &key_length, span);
    hash = ac_dict_hash(key_bytes, key_length);
    entry = ac_dict_find(dict, key_bytes, key_length, hash, span);
    if (entry != NULL) {
        entry->value = value;
        return;
    }

    ac_dict_prepare_insert(dict, span);
    entry = ac_dict_probe(dict, key_bytes, key_length, hash, &found, span);
    if (found) {
        entry->value = value;
        return;
    }
    if (entry->state == AC_DICT_EMPTY)
        dict->occupied++;
    entry->hash = hash;
    entry->key = key_value;
    entry->value = value;
    entry->state = AC_DICT_OCCUPIED;
    dict->count++;
}

static AcValue ac_list_new(AcSpan span)
{
    AcList *list = (AcList *)ac_heap_allocate(sizeof(*list), AC_HEAP_LIST, span);
    AcValue value = ac_null();

    list->values = NULL;
    list->count = 0;
    list->capacity = 0;
    value.kind = AC_VALUE_LIST;
    value.allocation = ac_heap_owner(list);
    value.as.list = list;
    return value;
}

static AcValue ac_list_push(AcValue target, AcValue value, AcSpan span)
{
    AcList *list = ac_require_list(target, span);

    if (list->count == SIZE_MAX)
        ac_fail(span, "List is too large.");
    ac_list_reserve(list, list->count + 1, span);
    list->values[list->count++] = value;
    return ac_num((long double)list->count);
}

static AcValue ac_list_pop(AcValue target, AcSpan span)
{
    AcList *list = ac_require_list(target, span);
    AcValue value;

    if (list->count == 0)
        return ac_null();
    value = list->values[--list->count];
    list->values[list->count] = ac_null();
    return value;
}

static AcValue ac_dict_new(AcSpan span)
{
    AcDict *dict = (AcDict *)ac_heap_allocate(sizeof(*dict), AC_HEAP_DICT, span);
    AcValue value = ac_null();

    dict->entries = NULL;
    dict->count = 0;
    dict->occupied = 0;
    dict->capacity = 0;
    value.kind = AC_VALUE_DICT;
    value.allocation = ac_heap_owner(dict);
    value.as.dict = dict;
    return value;
}

static AcValue ac_dict_has(AcValue target, AcValue key_value, AcSpan span)
{
    AcDict *dict = ac_require_dict(target, span);
    const char *key_bytes;
    size_t key_length;
    uint64_t hash;

    ac_require_dict_key(key_value, &key_bytes, &key_length, span);
    hash = ac_dict_hash(key_bytes, key_length);
    return ac_bool(ac_dict_find(dict, key_bytes, key_length, hash, span) != NULL);
}

static AcValue ac_dict_remove(AcValue target, AcValue key_value, AcSpan span)
{
    AcDict *dict = ac_require_dict(target, span);
    const char *key_bytes;
    size_t key_length;
    uint64_t hash;
    AcDictEntry *entry;

    ac_require_dict_key(key_value, &key_bytes, &key_length, span);
    hash = ac_dict_hash(key_bytes, key_length);
    entry = ac_dict_find(dict, key_bytes, key_length, hash, span);
    if (entry == NULL)
        return ac_bool(0);
    entry->hash = 0;
    entry->key = ac_null();
    entry->value = ac_null();
    entry->state = AC_DICT_DELETED;
    dict->count--;
    if (dict->count == 0) {
        memset(dict->entries, 0, dict->capacity * sizeof(*dict->entries));
        dict->occupied = 0;
    }
    return ac_bool(1);
}

static AcValue ac_dict_keys(AcValue target, AcSpan span)
{
    AcDict *dict = ac_require_dict(target, span);
    AcValue *keys = NULL;
    AcValue result;
    size_t found = 0;
    size_t index;

    if (dict->count != 0) {
        size_t bytes = ac_collection_bytes(dict->count, sizeof(*keys), span);
        keys = (AcValue *)malloc(bytes);
        if (keys == NULL)
            ac_fail(span, "Out of memory while collecting dictionary keys.");
        for (index = 0; index < dict->capacity; index++) {
            if (dict->entries[index].state == AC_DICT_OCCUPIED)
                keys[found++] = dict->entries[index].key;
        }
        if (found != dict->count) {
            free(keys);
            ac_fail(span, "Invalid dictionary key count.");
        }
    }

    result = ac_array(keys, dict->count, span);
    free(keys);
    return result;
}

static size_t ac_collection_length(AcValue target, AcSpan span)
{
    if (target.kind == AC_VALUE_LIST)
        return ac_require_list(target, span)->count;
    if (target.kind == AC_VALUE_DICT)
        return ac_require_dict(target, span)->count;
    ac_fail(span, "Collection length requires a list or dictionary.");
}

static AcValue ac_collection_get(AcValue target, AcValue index, AcSpan span)
{
    if (target.kind == AC_VALUE_LIST) {
        AcList *list = ac_require_list(target, span);
        return list->values[ac_list_index(index, list->count, span)];
    }
    if (target.kind == AC_VALUE_DICT) {
        AcDict *dict = ac_require_dict(target, span);
        const char *key_bytes;
        size_t key_length;
        uint64_t hash;
        AcDictEntry *entry;

        ac_require_dict_key(index, &key_bytes, &key_length, span);
        hash = ac_dict_hash(key_bytes, key_length);
        entry = ac_dict_find(dict, key_bytes, key_length, hash, span);
        return entry == NULL ? ac_null() : entry->value;
    }
    ac_fail(span, "Indexing requires a list or dictionary.");
}

static void ac_collection_check_assignment(AcValue target, AcValue index, AcSpan span)
{
    if (target.kind == AC_VALUE_LIST) {
        AcList *list = ac_require_list(target, span);
        (void)ac_list_index(index, list->count, span);
        return;
    }
    if (target.kind == AC_VALUE_DICT) {
        const char *key_bytes;
        size_t key_length;

        (void)ac_require_dict(target, span);
        ac_require_dict_key(index, &key_bytes, &key_length, span);
        return;
    }
    ac_fail(span, "Indexed assignment requires a list or dictionary.");
}

static void ac_collection_assign(
    AcValue target,
    AcValue index,
    AcValue value,
    AcSpan span)
{
    if (target.kind == AC_VALUE_LIST) {
        AcList *list = ac_require_list(target, span);
        list->values[ac_list_index(index, list->count, span)] = value;
        return;
    }
    if (target.kind == AC_VALUE_DICT) {
        AcDict *dict = ac_require_dict(target, span);
        const char *key_bytes;
        size_t key_length;

        ac_require_dict_key(index, &key_bytes, &key_length, span);
        ac_dict_set(dict, index, value, span);
        return;
    }
    ac_fail(span, "Indexed assignment requires a list or dictionary.");
}

static void ac_list_trace(AcList *list)
{
    size_t index;

    if (list == NULL)
        return;
    for (index = 0; index < list->count; index++)
        ac_gc_mark(list->values[index]);
}

static void ac_dict_trace(AcDict *dict)
{
    size_t index;

    if (dict == NULL)
        return;
    for (index = 0; index < dict->capacity; index++) {
        if (dict->entries[index].state == AC_DICT_OCCUPIED) {
            ac_gc_mark(dict->entries[index].key);
            ac_gc_mark(dict->entries[index].value);
        }
    }
}

static void ac_list_dispose(AcList *list)
{
    if (list == NULL)
        return;
    free(list->values);
    list->values = NULL;
    list->count = 0;
    list->capacity = 0;
}

static void ac_dict_dispose(AcDict *dict)
{
    if (dict == NULL)
        return;
    free(dict->entries);
    dict->entries = NULL;
    dict->count = 0;
    dict->occupied = 0;
    dict->capacity = 0;
}
