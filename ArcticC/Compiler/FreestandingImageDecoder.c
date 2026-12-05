#include <stddef.h>

enum
{
    ImageDimensionLimit = 512,
    ThumbnailSize = 64,
    ArenaLimit = 6 * 1024 * 1024,
    ArenaAlignment = 16,
};

// Blocks and their payloads are aligned, with a fixed-size header. The
// decoder is used by the single guest painter and never retains allocations.
typedef struct ImageBlock
{
    unsigned capacity;
    unsigned available;
} ImageBlock;

static ImageBlock *arenaFirst;
static unsigned char *arenaEnd;

static void *copy_memory(void *destination, const void *source, size_t count)
{
    unsigned char *target = destination;
    const unsigned char *input = source;
    for (size_t index = 0; index < count; ++index)
        target[index] = input[index];
    return destination;
}

static void *fill_memory(void *destination, int value, size_t count)
{
    unsigned char *target = destination;
    for (size_t index = 0; index < count; ++index)
        target[index] = (unsigned char)value;
    return destination;
}

static unsigned rounded_capacity(size_t size)
{
    if (size > ArenaLimit)
        return 0;
    if (size == 0)
        return ArenaAlignment;
    return ((unsigned)size + (ArenaAlignment - 1)) & ~(ArenaAlignment - 1U);
}

static int initialize_arena(void *scratch, unsigned bytes)
{
    unsigned misalignment = (unsigned)((__UINTPTR_TYPE__)scratch & (ArenaAlignment - 1U));
    unsigned padding = (ArenaAlignment - misalignment) & (ArenaAlignment - 1U);
    if (bytes > ArenaLimit)
        bytes = ArenaLimit;
    if (bytes < padding + 2 * ArenaAlignment)
        return 0;
    unsigned usable = (bytes - padding) & ~(ArenaAlignment - 1U);
    unsigned char *start = (unsigned char *)scratch + padding;
    arenaEnd = start + usable;
    arenaFirst = (ImageBlock *)start;
    arenaFirst->capacity = usable - ArenaAlignment;
    arenaFirst->available = 1;
    return 1;
}

static unsigned char *block_payload(ImageBlock *block)
{
    return (unsigned char *)block + ArenaAlignment;
}

static ImageBlock *next_block(ImageBlock *block)
{
    unsigned char *next = block_payload(block) + block->capacity;
    return next < arenaEnd ? (ImageBlock *)next : NULL;
}

static void claim_block(ImageBlock *block, unsigned capacity)
{
    unsigned leftover = block->capacity - capacity;
    if (leftover >= 2 * ArenaAlignment)
    {
        ImageBlock *rest = (ImageBlock *)(block_payload(block) + capacity);
        rest->capacity = leftover - ArenaAlignment;
        rest->available = 1;
        block->capacity = capacity;
    }
    block->available = 0;
}

static void *allocate_image(size_t size)
{
    unsigned capacity = rounded_capacity(size);
    if (capacity == 0)
        return NULL;
    for (ImageBlock *block = arenaFirst; block != NULL; block = next_block(block))
    {
        if (block->available && block->capacity >= capacity)
        {
            claim_block(block, capacity);
            return block_payload(block);
        }
    }
    return NULL;
}

static void release_image(void *pointer)
{
    if (pointer == NULL)
        return;
    ImageBlock *block = (ImageBlock *)((unsigned char *)pointer - ArenaAlignment);
    ImageBlock *next = next_block(block);
    block->available = 1;
    if (next != NULL && next->available)
        block->capacity += ArenaAlignment + next->capacity;

    for (ImageBlock *previous = arenaFirst; previous != block; previous = next_block(previous))
    {
        if (next_block(previous) == block && previous->available)
        {
            previous->capacity += ArenaAlignment + block->capacity;
            return;
        }
    }
}

static void *resize_image(void *pointer, size_t size)
{
    if (pointer == NULL)
        return allocate_image(size);
    unsigned capacity = rounded_capacity(size);
    if (capacity == 0)
        return NULL;
    ImageBlock *block = (ImageBlock *)((unsigned char *)pointer - ArenaAlignment);
    if (block->capacity >= capacity)
        return pointer;
    ImageBlock *next = next_block(block);
    if (next != NULL && next->available && block->capacity + ArenaAlignment + next->capacity >= capacity)
    {
        block->capacity += ArenaAlignment + next->capacity;
        claim_block(block, capacity);
        return pointer;
    }
    void *replacement = allocate_image(size);
    if (replacement != NULL)
    {
        copy_memory(replacement, pointer, block->capacity);
        release_image(pointer);
    }
    return replacement;
}

#define STB_IMAGE_STATIC
#define STB_IMAGE_IMPLEMENTATION
#define STBI_ONLY_PNG
#define STBI_ONLY_JPEG
#define STBI_NO_SIMD
#define STBI_NO_STDIO
#define STBI_NO_HDR
#define STBI_NO_LINEAR
#define STBI_NO_THREAD_LOCALS
#define STBI_NO_FAILURE_STRINGS
#define STBI_MAX_DIMENSIONS ImageDimensionLimit
#define STBI_MALLOC(size) allocate_image(size)
#define STBI_REALLOC(pointer, size) resize_image(pointer, size)
#define STBI_FREE(pointer) release_image(pointer)
#define STBI_ASSERT(expression) ((void)0)
#define memcpy copy_memory
#define memset fill_memory
// stb_image v2.34, nothings/stb at 6b5799bae8a1fe3792691ef4b72ae26434c3e799.
#include "ThirdParty/stb_image.h"
#undef memcpy
#undef memset

static unsigned fitted_dimension(unsigned shorter, unsigned longer)
{
    unsigned fitted = (shorter * ThumbnailSize + longer / 2) / longer;
    return fitted != 0 ? fitted : 1;
}

// x86 cdecl, with an explicit symbol name for both GNU ELF and MinGW. The
// independent output buffer holds ThumbnailSize * ThumbnailSize * 4 bytes.
int boot_decode_image_thumbnail(const unsigned char *data, unsigned len, unsigned char *bgra,
    int *width, int *height, void *scratch, unsigned scratchBytes) __asm__("boot_decode_image_thumbnail");

int boot_decode_image_thumbnail(const unsigned char *data, unsigned len, unsigned char *bgra,
    int *width, int *height, void *scratch, unsigned scratchBytes)
{
    if (width == NULL || height == NULL)
        return 0;
    *width = 0;
    *height = 0;
    if (data == NULL || len == 0 || len > INT_MAX || bgra == NULL || scratch == NULL ||
        !initialize_arena(scratch, scratchBytes))
        return 0;

    int sourceWidth = 0;
    int sourceHeight = 0;
    stbi_uc *rgba = stbi_load_from_memory(data, (int)len, &sourceWidth, &sourceHeight, NULL, STBI_rgb_alpha);
    if (rgba != NULL && sourceWidth > 0 && sourceHeight > 0 &&
        sourceWidth <= ImageDimensionLimit && sourceHeight <= ImageDimensionLimit)
    {
        unsigned outputWidth = ThumbnailSize;
        unsigned outputHeight = ThumbnailSize;
        if (sourceWidth >= sourceHeight)
            outputHeight = fitted_dimension((unsigned)sourceHeight, (unsigned)sourceWidth);
        else
            outputWidth = fitted_dimension((unsigned)sourceWidth, (unsigned)sourceHeight);

        unsigned xStep = ((unsigned)sourceWidth << 16) / outputWidth;
        unsigned yStep = ((unsigned)sourceHeight << 16) / outputHeight;
        for (unsigned y = 0; y < outputHeight; ++y)
        {
            const unsigned char *row = rgba + ((y * yStep) >> 16) * (unsigned)sourceWidth * 4;
            for (unsigned x = 0; x < outputWidth; ++x)
            {
                const unsigned char *pixel = row + ((x * xStep) >> 16) * 4;
                *bgra++ = pixel[2];
                *bgra++ = pixel[1];
                *bgra++ = pixel[0];
                *bgra++ = pixel[3];
            }
        }
        *width = (int)outputWidth;
        *height = (int)outputHeight;
    }
    arenaFirst = NULL;
    arenaEnd = NULL;
    return *width != 0;
}
