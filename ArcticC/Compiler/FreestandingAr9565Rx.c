/* AR9565 uses the AR9003 enhanced DMA receive format. The hardware writes
   twelve little-endian status words before the MPDU and includes its FCS.
   Reference: Linux ath9k ar9003_mac.h, ar9003_mac.c, mac.h, and init.c. */
enum
{
    BootAr9565RxPending = 0,
    BootAr9565RxReady = 1,
    BootAr9565RxRejected = -1,
    AR9565_RX_STATUS_BYTES = 48,
    AR9565_RX_FCS_BYTES = 4,
    AR9565_RX_MIN_HEADER_BYTES = 10,

    AR9565_RX_WORD_INFO = 0,
    AR9565_RX_WORD_LENGTH = 2,
    AR9565_RX_WORD_RESULT = 11,
    AR9565_RX_DESC_CLASS = 0xc000,
    AR9565_RX_DESC_VENDOR = 0x168c,
    AR9565_RX_LENGTH = 0x0fff,
    AR9565_RX_MORE = 0x1000,
    AR9565_RX_DONE = 1u << 0,
    AR9565_RX_FRAME_OK = 1u << 1,
    AR9565_RX_AGGREGATE = 1u << 17,
};

typedef struct BootAr9565RxFrame
{
    const unsigned char *mpdu;
    unsigned length;
} BootAr9565RxFrame;

static unsigned boot_ar9565_rx_word(const unsigned char *buffer, unsigned word)
{
    const unsigned char *value = buffer + 4 * word;
    return (unsigned)value[0] | (unsigned)value[1] << 8 |
        (unsigned)value[2] << 16 | (unsigned)value[3] << 24;
}

/* Use a stable, CPU-owned snapshot. This decoder supports single-buffer,
   non-aggregated frames, which include management beacons and EAPOL. */
static int boot_ar9565_rx_frame(const unsigned char *buffer, unsigned capacity, BootAr9565RxFrame *out)
{
    if (buffer == 0 || out == 0 || capacity < AR9565_RX_STATUS_BYTES)
        return BootAr9565RxRejected;

    unsigned result = boot_ar9565_rx_word(buffer, AR9565_RX_WORD_RESULT);
    if ((result & AR9565_RX_DONE) == 0)
        return BootAr9565RxPending;

    unsigned info = boot_ar9565_rx_word(buffer, AR9565_RX_WORD_INFO);
    unsigned lengthWord = boot_ar9565_rx_word(buffer, AR9565_RX_WORD_LENGTH);
    unsigned length = lengthWord & AR9565_RX_LENGTH;
    if (info >> 16 != AR9565_RX_DESC_VENDOR || (info & AR9565_RX_DESC_CLASS) != 0 ||
        (result & (AR9565_RX_FRAME_OK | AR9565_RX_AGGREGATE)) != AR9565_RX_FRAME_OK ||
        (lengthWord & AR9565_RX_MORE) != 0 || length < AR9565_RX_MIN_HEADER_BYTES + AR9565_RX_FCS_BYTES ||
        length > capacity - AR9565_RX_STATUS_BYTES)
        return BootAr9565RxRejected;

    out->mpdu = buffer + AR9565_RX_STATUS_BYTES;
    out->length = length - AR9565_RX_FCS_BYTES;
    return BootAr9565RxReady;
}
