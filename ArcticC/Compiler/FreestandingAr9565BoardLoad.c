/* Restore hardware board records. The ath9k templates are compression
   dictionaries; a template alone is never a usable board calibration. */
#include "FreestandingAr9565BoardTemplates.h"

static int ar9565_board_mac_valid(const unsigned char *mac)
{
    unsigned any = 0;
    for (unsigned index = 0; index < 6; ++index)
        any |= mac[index];
    if (any == 0 || (mac[0] & 1u) != 0)
        return 0;
    for (unsigned index = 0; index < sizeof(bootAr9565BoardTemplates) / sizeof(bootAr9565BoardTemplates[0]); ++index)
    {
        unsigned different = 0;
        for (unsigned byte = 0; byte < 6; ++byte)
            different |= mac[byte] ^ bootAr9565BoardTemplates[index][2 + byte];
        if (different == 0)
            return 0;
    }
    return 1;
}

static int ar9565_restore_board_area(const BootAr9565Io *io, BootAr9565BoardSource source,
    unsigned address, unsigned char *board)
{
    unsigned char payload[AR9565_BOARD_MAX_PAYLOAD];
    int restored = 0;
    /* Each successive record consumes bytes. Limit traversal on corrupt firmware. */
    for (unsigned count = 0; count < 32 && address >= 5; ++count)
    {
        BootAr9565BoardBlock block;
        BootAr9565BoardResult result = boot_ar9565_read_board_block(io, source, address, payload, sizeof(payload), &block);
        if (result == BootAr9565BoardEmpty)
            return restored && board[0] == 2 && ar9565_board_mac_valid(board + 2);
        if (result != BootAr9565BoardVerified)
            return 0;
        const unsigned char *base = 0;
        if (block.referenceTemplate >= 2 && block.referenceTemplate <= 6)
            base = bootAr9565BoardTemplates[block.referenceTemplate - 2];
        if (block.referenceTemplate == 0 && restored)
            base = board;
        if (!boot_ar9565_restore_board_image(&block, payload, block.length, base, board, BootAr9565BoardImageBytes))
            return 0;
        restored = 1;
        if (block.bytesConsumed > address)
            return board[0] == 2 && ar9565_board_mac_valid(board + 2);
        address -= block.bytesConsumed;
    }
    return address < 5 && restored && board[0] == 2 && ar9565_board_mac_valid(board + 2);
}

static int boot_ar9565_load_board(const BootAr9565Io *io, unsigned char *image)
{
    static const struct { BootAr9565BoardSource source; unsigned address; } areas[] =
    {
        {BootAr9565BoardEeprom, 0x3ff}, {BootAr9565BoardEeprom, 0xfff}, {BootAr9565BoardEeprom, 0x1ff},
        {BootAr9565BoardOtp, 0x3ff}, {BootAr9565BoardOtp, 0x1ff},
    };
    for (unsigned index = 0; index < sizeof(areas) / sizeof(areas[0]); ++index)
        if (ar9565_restore_board_area(io, areas[index].source, areas[index].address, image))
            return 1;
    return 0;
}
