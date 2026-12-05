#ifndef ARCTICC_FREESTANDING_AR9565_IO_H
#define ARCTICC_FREESTANDING_AR9565_IO_H

/* Access an already claimed AR9565 BAR0 through ordered, little-endian 32-bit
   operations. The transport must flush posted writes before applying a delay.
   A failed read reports all bits set. The caller serializes access. */
typedef struct BootAr9565Io
{
    void *context;
    unsigned (*read)(void *context, unsigned offset);
    void (*write)(void *context, unsigned offset, unsigned value);
    void (*delayMicroseconds)(void *context, unsigned microseconds);
} BootAr9565Io;

#endif
