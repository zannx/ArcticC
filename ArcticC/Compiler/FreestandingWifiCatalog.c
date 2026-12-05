/* Reference PCI and USB hardware IDs for discovery. The family names refer to the
   upstream drivers used to verify the IDs. This table has no driver callbacks. */
typedef struct BootWifiChip
{
    unsigned vendor;
    unsigned device;
    const char *name;
    const char *family;
} BootWifiChip;

static const BootWifiChip bootWifiPciChips[] =
{
    /* Linux drivers/net/wireless/realtek/rtl818x/rtl8180/dev.c. */
    {0x10ec, 0x8180, "Realtek RTL8180", "rtl818x"},
    {0x10ec, 0x8185, "Realtek RTL8185", "rtl818x"},
    {0x10ec, 0x8199, "Realtek RTL8187SE", "rtl818x"},

    /* Linux drivers/net/wireless/realtek/rtlwifi/ per-model sw.c PCI tables. */
    {0x10ec, 0x002b, "Realtek RTL8192DE", "rtlwifi"},
    {0x10ec, 0x8171, "Realtek RTL8192SE/RTL8191SE", "rtlwifi"},
    {0x10ec, 0x8172, "Realtek RTL8192SE/RTL8191SE", "rtlwifi"},
    {0x10ec, 0x8173, "Realtek RTL8192SE/RTL8191SE", "rtlwifi"},
    {0x10ec, 0x8174, "Realtek RTL8192SE/RTL8191SE", "rtlwifi"},
    {0x10ec, 0x8176, "Realtek RTL8192CE/RTL8188CE", "rtlwifi"},
    {0x10ec, 0x8177, "Realtek RTL8192CE/RTL8188CE", "rtlwifi"},
    {0x10ec, 0x8178, "Realtek RTL8192CE/RTL8188CE", "rtlwifi"},
    {0x10ec, 0x8179, "Realtek RTL8188EE", "rtlwifi"},
    {0x10ec, 0x818b, "Realtek RTL8192EE", "rtlwifi"},
    {0x10ec, 0x8191, "Realtek RTL8192CE/RTL8188CE", "rtlwifi"},
    {0x10ec, 0x8192, "Realtek RTL8192SE/RTL8191SE", "rtlwifi"},
    {0x10ec, 0x8193, "Realtek RTL8192DE", "rtlwifi"},
    {0x10ec, 0x8723, "Realtek RTL8723AE", "rtlwifi"},
    {0x10ec, 0x8812, "Realtek RTL8812AE", "rtlwifi"},
    {0x10ec, 0x8821, "Realtek RTL8821AE", "rtlwifi"},
    {0x10ec, 0xb723, "Realtek RTL8723BE", "rtlwifi"},

    /* Linux drivers/net/wireless/realtek/{rtw88,rtw89}/ per-model PCI tables. */
    {0x10ec, 0x8813, "Realtek RTL8814AE", "rtw88"},
    {0x10ec, 0x882d, "Realtek RTL8922DE family", "rtw89"},
    {0x10ec, 0x8852, "Realtek RTL8852AE", "rtw89"},
    {0x10ec, 0x8922, "Realtek RTL8922AE family", "rtw89"},
    {0x10ec, 0x892b, "Realtek RTL8922AE family", "rtw89"},
    {0x10ec, 0x892d, "Realtek RTL8922DE family", "rtw89"},
    {0x10ec, 0x895d, "Realtek RTL8922DE family", "rtw89"},
    {0x10ec, 0xa85a, "Realtek RTL8852AE", "rtw89"},
    {0x10ec, 0xb520, "Realtek RTL8852BE-VT", "rtw89"},
    {0x10ec, 0xb821, "Realtek RTL8821CE", "rtw88"},
    {0x10ec, 0xb822, "Realtek RTL8822BE", "rtw88"},
    {0x10ec, 0xb851, "Realtek RTL8851BE", "rtw89"},
    {0x10ec, 0xb852, "Realtek RTL8852BE", "rtw89"},
    {0x10ec, 0xb85b, "Realtek RTL8852BE", "rtw89"},
    {0x10ec, 0xc821, "Realtek RTL8821CE", "rtw88"},
    {0x10ec, 0xc822, "Realtek RTL8822CE", "rtw88"},
    {0x10ec, 0xc82f, "Realtek RTL8822CE", "rtw88"},
    {0x10ec, 0xc852, "Realtek RTL8852CE", "rtw89"},
    {0x10ec, 0xd723, "Realtek RTL8723DE", "rtw88"},

    /* Linux drivers/net/wireless/mediatek/mt76/{mt7921,mt7925}/pci.c. */
    {0x14c3, 0x0608, "MediaTek MT7921 family (RZ608)", "mt76"},
    {0x14c3, 0x0616, "MediaTek MT7922 family (RZ616)", "mt76"},
    {0x14c3, 0x7902, "MediaTek MT7902", "mt76"},
    {0x14c3, 0x7920, "MediaTek MT7920", "mt76"},
    {0x14c3, 0x7922, "MediaTek MT7922", "mt76"},
    {0x14c3, 0x7925, "MediaTek MT7925", "mt76"},
    {0x14c3, 0x7961, "MediaTek MT7921", "mt76"},

    /* Linux drivers/net/wireless/broadcom/brcm80211, brcmfmac/pcie.c
       and include/brcm_hw_ids.h. */
    {0x14e4, 0x43a3, "Broadcom BCM4350", "brcmfmac"},
    {0x14e4, 0x43ba, "Broadcom BCM43602", "brcmfmac"},
    {0x14e4, 0x43ec, "Broadcom BCM4356", "brcmfmac"},
    {0x14e4, 0x4464, "Broadcom BCM4364", "brcmfmac"},

    /* Linux drivers/net/wireless/ath, ath9k/pci.c, ath10k/{pci.c,hw.h} and ath11k/pci.c. */
    {0x168c, 0x0036, "Qualcomm Atheros AR9565", "ath9k"},
    {0x168c, 0x003c, "Qualcomm Atheros QCA988X", "ath10k"},
    {0x168c, 0x003e, "Qualcomm Atheros QCA6174", "ath10k"},
    {0x168c, 0x0041, "Qualcomm Atheros QCA6164", "ath10k"},
    {0x17cb, 0x1101, "Qualcomm QCA6390", "ath11k"},
    {0x17cb, 0x1103, "Qualcomm WCN6855", "ath11k"},
    {0x17cb, 0x1104, "Qualcomm QCN9074", "ath11k"},

    /* Linux drivers/net/wireless/intel/iwlwifi/pcie/drv.c.
       Subsystem IDs can refine OEM variant names. */
    {0x8086, 0x2526, "Intel 9000-series Wi-Fi", "iwlwifi"},
    {0x8086, 0x2723, "Intel Wi-Fi 6 AX200", "iwlwifi"},
    {0x8086, 0x2725, "Intel Wi-Fi 6E AX210", "iwlwifi"},
    {0x8086, 0x272b, "Intel Wi-Fi 7 BE200", "iwlwifi"},
};

static const BootWifiChip bootWifiUsbChips[] =
{
    /* Linux drivers/net/wireless/realtek/rtl818x/rtl8187/dev.c. */
    {0x0bda, 0x8187, "Realtek RTL8187", "rtl818x"},
    {0x0bda, 0x8189, "Realtek RTL8187B", "rtl818x"},
    {0x0bda, 0x8197, "Realtek RTL8187B", "rtl818x"},
    {0x0bda, 0x8198, "Realtek RTL8187B", "rtl818x"},

    /* Linux rtlwifi/{rtl8192cu,rtl8192du}/sw.c tables. rtl8xxxu can also
       match some of these IDs via its experimental option. */
    {0x0bda, 0x018a, "Realtek RTL8188CTV", "rtlwifi"},
    {0x0bda, 0x0193, "Realtek RTL8192DU family", "rtlwifi"},
    {0x0bda, 0x317f, "Realtek RTL8192CU family", "rtlwifi"},
    {0x0bda, 0x5088, "Realtek RTL8192CU family", "rtlwifi"},
    {0x0bda, 0x8111, "Realtek RTL8192DU family", "rtlwifi"},
    {0x0bda, 0x8170, "Realtek RTL8188CE-VAU", "rtlwifi"},
    {0x0bda, 0x8176, "Realtek RTL8188CU", "rtlwifi"},
    {0x0bda, 0x8177, "Realtek RTL8188CU", "rtlwifi"},
    {0x0bda, 0x8178, "Realtek RTL8192CU", "rtlwifi"},
    {0x0bda, 0x817a, "Realtek RTL8188CU", "rtlwifi"},
    {0x0bda, 0x817b, "Realtek RTL8188CU", "rtlwifi"},
    {0x0bda, 0x817c, "Realtek RTL8192CE-VAU", "rtlwifi"},
    {0x0bda, 0x817d, "Realtek RTL8188RU", "rtlwifi"},
    {0x0bda, 0x817e, "Realtek RTL8188CE-VAU", "rtlwifi"},
    {0x0bda, 0x817f, "Realtek RTL8188RU", "rtlwifi"},
    {0x0bda, 0x8186, "Realtek RTL8192CE-VAU", "rtlwifi"},
    {0x0bda, 0x818a, "Realtek RTL8188CUS-VL", "rtlwifi"},
    {0x0bda, 0x8191, "Realtek RTL8192CU family", "rtlwifi"},
    {0x0bda, 0x8193, "Realtek RTL8192DU family", "rtlwifi"},
    {0x0bda, 0x8194, "Realtek RTL8192DU family", "rtlwifi"},
    {0x0bda, 0x819a, "Realtek RTL8192CU family", "rtlwifi"},
    {0x0bda, 0x8754, "Realtek RTL8188CU family", "rtlwifi"},
    {0x0bda, 0xe194, "Realtek RTL8192DU family", "rtlwifi"},

    /* Linux rtl8xxxu/core.c non-experimental IDs. The upstream driver also
       checks the USB interface descriptor before binding. */
    {0x0bda, 0x0179, "Realtek RTL8188ETV", "rtl8xxxu"},
    {0x0bda, 0x0724, "Realtek RTL8723AU", "rtl8xxxu"},
    {0x0bda, 0x1724, "Realtek RTL8723AU", "rtl8xxxu"},
    {0x0bda, 0x2005, "Realtek RTL8710BU", "rtl8xxxu"},
    {0x0bda, 0x318b, "Realtek RTL8192FU", "rtl8xxxu"},
    {0x0bda, 0x8179, "Realtek RTL8188EU", "rtl8xxxu"},
    {0x0bda, 0x818b, "Realtek RTL8192EU", "rtl8xxxu"},
    {0x0bda, 0x8724, "Realtek RTL8723AU", "rtl8xxxu"},
    {0x0bda, 0xb711, "Realtek RTL8710BU", "rtl8xxxu"},
    {0x0bda, 0xb720, "Realtek RTL8723BU", "rtl8xxxu"},
    {0x0bda, 0xf179, "Realtek RTL8188FU", "rtl8xxxu"},
    {0x0bda, 0xf192, "Realtek RTL8192FU", "rtl8xxxu"},
    {0x0bda, 0xffef, "Realtek RTL8188EU family", "rtl8xxxu"},
};

static const BootWifiChip *boot_wifi_find(const BootWifiChip *chips, unsigned count,
    unsigned vendor, unsigned device)
{
    for (unsigned index = 0; index < count; ++index)
    {
        const BootWifiChip *chip = &chips[index];
        if (chip->vendor == vendor && chip->device == device)
            return chip;
    }
    return 0;
}

static const BootWifiChip *boot_wifi_identify(unsigned vendor, unsigned device)
{
    return boot_wifi_find(bootWifiPciChips, sizeof(bootWifiPciChips) / sizeof(bootWifiPciChips[0]), vendor, device);
}

static const BootWifiChip *boot_wifi_identify_usb(unsigned vendor, unsigned device)
{
    return boot_wifi_find(bootWifiUsbChips, sizeof(bootWifiUsbChips) / sizeof(bootWifiUsbChips[0]), vendor, device);
}
