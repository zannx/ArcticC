/* Check the public release channel and retain a verified image in scratch RAM. */
#ifndef ARCTICC_UPDATE_VERSION
#define ARCTICC_UPDATE_VERSION "0.0.0"
#endif

#define NET_CMD_WRITE(literal) boot_network_command_write(literal, sizeof(literal) - 1)

enum
{
    BootUpdateManifestBytes = 256,
    BootUpdateMinImageBytes = 4096,
    BootUpdateMaxImageBytes = 8 * 1024 * 1024,
    BootUpdateVersionBytes = 17,
};

typedef struct BootUpdateManifest
{
    char version[BootUpdateVersionBytes + 1];
    unsigned versionParts[3];
    unsigned size;
    unsigned char sha256[32];
} BootUpdateManifest;

extern unsigned char *boot_update_scratch_take(unsigned bytes) __asm__("boot_scratch_take") __attribute__((regparm(1)));
extern void boot_update_scratch_release(unsigned char *bytes) __asm__("boot_scratch_release") __attribute__((regparm(1)));

static const char bootUpdateReleasePath[] = "/zannx/ArcticC-OS/releases/";
static const char bootUpdateManifestUrl[] = "https://github.com/zannx/ArcticC-OS/releases/latest/download/ArcticC-OS.update?check=";
static const char bootUpdateImagePrefix[] = "https://github.com/zannx/ArcticC-OS/releases/download/v";
static const char bootUpdateImageSuffix[] = "/ArcticC-OS.bin";
static unsigned char *bootUpdateImage;
static BootUpdateManifest bootUpdateStaged;

static int update_manifest_url(char url[sizeof(bootUpdateManifestUrl) + 16])
{
    static const char hex[] = "0123456789abcdef";
    unsigned char random[32];
    if (!tls_random(random))
        return 0;
    unsigned cursor = sizeof(bootUpdateManifestUrl) - 1;
    net_copy((unsigned char *)url, (const unsigned char *)bootUpdateManifestUrl, cursor);
    for (unsigned index = 0; index < 8; ++index)
    {
        url[cursor++] = hex[random[index] >> 4];
        url[cursor++] = hex[random[index] & 15u];
    }
    url[cursor] = 0;
    return 1;
}

static int update_version(NetCommandArgument input, unsigned parts[3])
{
    for (unsigned index = 0; index < 3; ++index)
    {
        unsigned length = net_cmd_http_part(input.text, input.length, '.');
        if (!length || length > 5 || (length > 1 && input.text[0] == '0') ||
            !net_cmd_decimal(input.text, length, 65535, &parts[index]))
            return 0;
        if (index == 2)
            return length == input.length;
        if (length == input.length)
            return 0;
        input.text += length + 1;
        input.length -= length + 1;
    }
    return 0;
}

static int update_compare(const unsigned left[3], const unsigned right[3])
{
    for (unsigned index = 0; index < 3; ++index)
        if (left[index] != right[index])
            return left[index] < right[index] ? -1 : 1;
    return 0;
}

static int update_manifest_value(NetCommandArgument *remaining, const char *prefix, unsigned prefixLength,
    NetCommandArgument *value)
{
    unsigned newline = net_cmd_http_part(remaining->text, remaining->length, '\n');
    if (newline == remaining->length || newline <= prefixLength ||
        !net_equal((const unsigned char *)remaining->text, (const unsigned char *)prefix, prefixLength))
        return 0;
    *value = (NetCommandArgument){remaining->text + prefixLength, newline - prefixLength};
    remaining->text += newline + 1;
    remaining->length -= newline + 1;
    return 1;
}

static int update_manifest(const unsigned char *bytes, unsigned length, BootUpdateManifest *manifest)
{
    static const char header[] = "ArcticC-OS-Update-v1\n";
    if (length < sizeof(header) - 1 || !net_equal(bytes, (const unsigned char *)header, sizeof(header) - 1))
        return 0;

    NetCommandArgument remaining = {(const char *)bytes + sizeof(header) - 1, length - (sizeof(header) - 1)};
    NetCommandArgument versionField, sizeField, digest;
    if (!update_manifest_value(&remaining, "version=", sizeof("version=") - 1, &versionField) ||
        versionField.length > BootUpdateVersionBytes || !update_version(versionField, manifest->versionParts) ||
        !update_manifest_value(&remaining, "size=", sizeof("size=") - 1, &sizeField) ||
        sizeField.length > 7 || sizeField.text[0] == '0' ||
        !net_cmd_decimal(sizeField.text, sizeField.length, BootUpdateMaxImageBytes, &manifest->size) ||
        manifest->size < BootUpdateMinImageBytes ||
        !update_manifest_value(&remaining, "sha256=", sizeof("sha256=") - 1, &digest) || remaining.length ||
        !net_cmd_http_pin(digest, manifest->sha256))
        return 0;

    net_copy((unsigned char *)manifest->version, (const unsigned char *)versionField.text, versionField.length);
    manifest->version[versionField.length] = 0;
    return 1;
}

static int update_origin_allowed(const BootHttpUrl *url)
{
    if (!url->secure || url->port != 443 || !url->hostnameLength)
        return 0;
    if (http_equal(url->hostname, url->hostnameLength, "github.com"))
        return url->targetLength > sizeof(bootUpdateReleasePath) - 1 &&
            net_equal((const unsigned char *)url->target, (const unsigned char *)bootUpdateReleasePath,
                sizeof(bootUpdateReleasePath) - 1);
    return http_equal(url->hostname, url->hostnameLength, "release-assets.githubusercontent.com");
}

static int update_fetch(const char *address, BootHttpOutput *output, unsigned wireLimit, unsigned timeout, BootHttpTransfer *transfer)
{
    BootHttpUrl url;
    if (!boot_net_address())
        return BootHttpNoAddress;
    if (!boot_http_url_text(address, &url))
        return BootHttpInvalidRedirect;

    unsigned started = boot_get_ticks();
    for (unsigned redirects = 0; ; ++redirects)
    {
        if (!update_origin_allowed(&url))
            return BootHttpInvalidRedirect;
        url.address = boot_dns_resolve(url.hostname, url.hostnameLength);
        if (!url.address)
            return BootHttpDnsFailed;
        unsigned elapsed = net_elapsed(started);
        if (elapsed >= timeout)
            return BootHttpReadFailed;

        int result = boot_http_get_bounded(&url, 0, output, transfer, wireLimit, timeout - elapsed);
        if (result != BootHttpRedirected)
            return result;
        if (redirects == BootHttpMaxRedirects)
            return BootHttpRedirectLimit;
        BootHttpUrl next;
        if (!net_cmd_http_redirect(&transfer->location, &url, &next))
            return BootHttpInvalidRedirect;
        /* Signed CDN targets must be sent without rewriting their path or query. */
        if (http_equal(next.hostname, next.hostnameLength, "github.com"))
            net_cmd_http_normalize_path(&next);
        url = next;
    }
}

static int update_response_ok(int result, const BootHttpOutput *output, const BootHttpTransfer *transfer)
{
    if (result == BootHttpComplete && output->status == 200)
        return 1;

    NET_CMD_WRITE("Update failed: ");
    if (result == BootHttpComplete)
    {
        NET_CMD_WRITE("release server returned HTTP ");
        net_cmd_unsigned(output->status);
        NET_CMD_WRITE(".\n");
    }
    else
    {
        const char *error = boot_http_error_text(result, transfer);
        net_cmd_text(error ? error : "Response exceeded the expected size.");
        NET_CMD_WRITE("\n");
    }
    return 0;
}

static void update_discard(void)
{
    if (bootUpdateImage)
    {
        boot_update_scratch_release(bootUpdateImage);
        bootUpdateImage = 0;
    }
}

static void update_status(void)
{
    NET_CMD_WRITE("Running ArcticC OS version: " ARCTICC_UPDATE_VERSION "\n");
    if (!bootUpdateImage)
    {
        NET_CMD_WRITE("No downloaded update in RAM.\n");
        return;
    }
    NET_CMD_WRITE("Verified image in RAM: ");
    net_cmd_text(bootUpdateStaged.version);
    NET_CMD_WRITE(" (");
    net_cmd_unsigned(bootUpdateStaged.size);
    NET_CMD_WRITE(" bytes). Restart clears RAM.\n");
}

static void update_download(const BootUpdateManifest *manifest)
{
    if (bootUpdateImage && bootUpdateStaged.size == manifest->size &&
        net_equal(bootUpdateStaged.sha256, manifest->sha256, sizeof(manifest->sha256)))
    {
        bootUpdateStaged = *manifest;
        update_status();
        return;
    }

    unsigned char *image = boot_update_scratch_take(manifest->size);
    if (!image)
    {
        NET_CMD_WRITE("Update failed: insufficient free RAM. Use update discard to free a staged image.\n");
        return;
    }

    char imageUrl[sizeof(bootUpdateImagePrefix) + BootUpdateVersionBytes + sizeof(bootUpdateImageSuffix) - 1];
    unsigned cursor = sizeof(bootUpdateImagePrefix) - 1;
    net_copy((unsigned char *)imageUrl, (const unsigned char *)bootUpdateImagePrefix, cursor);
    for (unsigned index = 0; manifest->version[index]; ++index)
        imageUrl[cursor++] = manifest->version[index];
    net_copy((unsigned char *)imageUrl + cursor, (const unsigned char *)bootUpdateImageSuffix, sizeof(bootUpdateImageSuffix));

    BootHttpOutput output = {.body = image, .capacity = manifest->size};
    BootHttpTransfer transfer;
    NET_CMD_WRITE("Downloading update to RAM.\n");
    int result = update_fetch(imageUrl, &output, manifest->size + 1024 * 1024, BootHttpMaxTransferTicks, &transfer);
    if (update_response_ok(result, &output, &transfer) && output.length == manifest->size)
    {
        unsigned char digest[32];
        br_sha256_context hash;
        br_sha256_init(&hash);
        br_sha256_update(&hash, image, output.length);
        br_sha256_out(&hash, digest);
        if (net_equal(digest, manifest->sha256, sizeof(digest)))
        {
            update_discard();
            bootUpdateImage = image;
            bootUpdateStaged = *manifest;
            NET_CMD_WRITE("Download verified by SHA-256.\n");
            update_status();
            return;
        }
        NET_CMD_WRITE("Update failed: SHA-256 did not match the release manifest.\n");
    }
    else if (result == BootHttpComplete && output.status == 200)
        NET_CMD_WRITE("Update failed: download size did not match the release manifest.\n");
    boot_update_scratch_release(image);
}

static int boot_update_command(int operation)
{
    if (operation == 2)
    {
        update_status();
        return 1;
    }
    if (operation == 3)
    {
        update_discard();
        NET_CMD_WRITE("Downloaded image cleared from RAM.\n");
        return 1;
    }

    unsigned current[3];
    if (!update_version((NetCommandArgument){ARCTICC_UPDATE_VERSION, sizeof(ARCTICC_UPDATE_VERSION) - 1}, current))
    {
        NET_CMD_WRITE("Update failed: running release version is invalid.\n");
        return 1;
    }

    unsigned char body[BootUpdateManifestBytes];
    char manifestUrl[sizeof(bootUpdateManifestUrl) + 16];
    if (!update_manifest_url(manifestUrl))
    {
        NET_CMD_WRITE("Update failed: secure randomness is unavailable.\n");
        return 1;
    }
    BootHttpOutput output = {.body = body, .capacity = sizeof(body)};
    BootHttpTransfer transfer;
    int result = update_fetch(manifestUrl, &output, BootHttpMaxWireBytes, BootHttpResponseTicks, &transfer);
    if (!update_response_ok(result, &output, &transfer))
        return 1;

    BootUpdateManifest manifest;
    if (!update_manifest(body, output.length, &manifest))
    {
        NET_CMD_WRITE("Update failed: invalid or unsupported release manifest.\n");
        return 1;
    }

    int comparison = update_compare(manifest.versionParts, current);
    if (comparison < 0 || (bootUpdateImage && update_compare(manifest.versionParts, bootUpdateStaged.versionParts) < 0))
        NET_CMD_WRITE("Update refused: the release channel points to an older version.\n");
    else if (operation == 1)
        update_download(&manifest);
    else if (comparison == 0)
        NET_CMD_WRITE("ArcticC OS is up to date (" ARCTICC_UPDATE_VERSION ").\n");
    else
    {
        NET_CMD_WRITE("Update available: ");
        net_cmd_text(manifest.version);
        NET_CMD_WRITE(". Run update download to verify it and keep it in RAM.\n");
    }
    return 1;
}

#undef NET_CMD_WRITE
