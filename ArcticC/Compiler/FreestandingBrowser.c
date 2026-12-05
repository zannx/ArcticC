/* Bounded document preview for the native desktop browser. */
enum
{
    BrowserUrlBytes = BootHttpMaxUrlBytes + 1,
    BrowserBodyBytes = 98304,
    BrowserLines = 192,
    BrowserColumns = 112,
    BrowserLineBytes = BrowserColumns * 4 + 1,
    BrowserTagBytes = 1024,
    BrowserLinks = 40,
    BrowserHistory = 8,
    BrowserNodes = 768,
    BrowserDepth = 28,
    BrowserAssets = 6,
    BrowserAssetBytes = 8192,
    BrowserMutations = 32,
    BrowserMutationBytes = 512,
};

typedef struct BrowserSpan
{
    const unsigned char *bytes;
    unsigned length;
} BrowserSpan;

#include "FreestandingBrowserCss.c"
#include "FreestandingBrowserJs.c"

typedef struct BrowserTag
{
    BrowserSpan name;
    BrowserSpan attributes;
    unsigned next;
    int closing;
} BrowserTag;

typedef struct BrowserNode
{
    BrowserSpan name;
    BrowserSpan attributes;
    BrowserSpan text;
    unsigned end;
    unsigned mutation;
} BrowserNode;

typedef struct BrowserMutation
{
    unsigned length;
    unsigned char text[BrowserMutationBytes];
} BrowserMutation;

typedef struct BrowserUrlText
{
    unsigned length;
    char bytes[BrowserUrlBytes];
} BrowserUrlText;

typedef struct BrowserLine
{
    unsigned length;
    char text[BrowserLineBytes];
    unsigned style;
    unsigned link;
    unsigned action;
    unsigned cells;
    BrowserCssStyle css;
} BrowserLine;

typedef struct BrowserLayout
{
    unsigned row;
    unsigned cells;
    unsigned wordBytes;
    unsigned wordCells;
    unsigned heading;
    unsigned link;
    unsigned action;
    int space;
    BrowserCssStyle css;
    unsigned char word[BrowserLineBytes];
} BrowserLayout;

typedef struct BrowserPaint
{
    unsigned background;
    unsigned color;
    unsigned leadingCells;
    unsigned bold;
} BrowserPaint;

static struct
{
    BrowserUrlText url;
    BrowserLine lines[BrowserLines];
    char links[BrowserLinks][BrowserUrlBytes];
    BrowserUrlText history[BrowserHistory];
    BrowserNode nodes[BrowserNodes];
    BrowserMutation mutations[BrowserMutations];
    unsigned char body[BrowserBodyBytes];
    char status[96];
    unsigned bodyLength;
    unsigned nodeCount;
    unsigned mutationCount;
    unsigned lineCount;
    unsigned linkCount;
    unsigned historyCount;
    unsigned columns;
    unsigned visibleRows;
    unsigned firstRow;
    unsigned background;
} browser;

static unsigned browser_string_length(const char *text, unsigned limit)
{
    unsigned length = 0;
    while (length < limit && text[length])
        ++length;
    return length;
}

static void browser_set_status(const char *message, unsigned httpStatus)
{
    unsigned used = 0;
    if (httpStatus)
    {
        browser.status[used++] = 'H';
        browser.status[used++] = 'T';
        browser.status[used++] = 'T';
        browser.status[used++] = 'P';
        browser.status[used++] = ' ';
        browser.status[used++] = (char)('0' + httpStatus / 100);
        browser.status[used++] = (char)('0' + httpStatus / 10 % 10);
        browser.status[used++] = (char)('0' + httpStatus % 10);
        if (message)
        {
            browser.status[used++] = ' ';
            browser.status[used++] = '-';
            browser.status[used++] = ' ';
        }
    }
    if (message)
    {
        unsigned length = browser_string_length(message, sizeof(browser.status) - used - 1);
        net_copy((unsigned char *)browser.status + used, (const unsigned char *)message, length);
        used += length;
    }
    browser.status[used] = 0;
}

static int browser_space(unsigned ch)
{
    return ch == ' ' || (ch >= '\t' && ch <= '\r');
}

static int browser_name_char(unsigned ch)
{
    return http_alphanumeric(ch) || ch == '-' || ch == ':' || ch == '_';
}

static int browser_tag_is(BrowserSpan name, const char *lower)
{
    return http_equal((const char *)name.bytes, name.length, lower);
}

static int browser_read_tag(const unsigned char *body, unsigned end, unsigned offset, BrowserTag *tag)
{
    if (end - offset > BrowserTagBytes)
        end = offset + BrowserTagBytes;
    unsigned cursor = offset + 1;
    tag->closing = cursor < end && body[cursor] == '/';
    cursor += tag->closing;
    if (cursor >= end || (body[cursor] | 32) < 'a' || (body[cursor] | 32) > 'z')
        return 0;
    unsigned nameStart = cursor;
    while (cursor < end && browser_name_char(body[cursor]))
        ++cursor;
    tag->name = (BrowserSpan){body + nameStart, cursor - nameStart};
    unsigned start = cursor;
    unsigned quote = 0;
    for (; cursor < end; ++cursor)
    {
        unsigned ch = body[cursor];
        if (quote)
        {
            if (ch == quote)
                quote = 0;
        }
        else if (ch == '\'' || ch == '"')
            quote = ch;
        else if (ch == '<')
            return 0;
        else if (ch == '>')
        {
            tag->attributes = (BrowserSpan){body + start, cursor - start};
            tag->next = cursor + 1;
            return 1;
        }
    }
    return 0;
}

static BrowserSpan browser_attribute(BrowserSpan attrs, const char *attribute)
{
    unsigned at = 0;
    while (at < attrs.length)
    {
        while (at < attrs.length && (browser_space(attrs.bytes[at]) || attrs.bytes[at] == '/'))
            ++at;
        unsigned name = at;
        while (at < attrs.length && browser_name_char(attrs.bytes[at]))
            ++at;
        if (at == name)
        {
            ++at;
            continue;
        }
        int matches = browser_tag_is((BrowserSpan){attrs.bytes + name, at - name}, attribute);
        while (at < attrs.length && browser_space(attrs.bytes[at]))
            ++at;
        if (at == attrs.length || attrs.bytes[at] != '=')
            continue;
        ++at;
        while (at < attrs.length && browser_space(attrs.bytes[at]))
            ++at;
        if (at == attrs.length)
            break;
        unsigned quote = attrs.bytes[at] == '"' || attrs.bytes[at] == '\'' ? attrs.bytes[at++] : 0;
        unsigned start = at;
        while (at < attrs.length && (quote ? attrs.bytes[at] != quote : !browser_space(attrs.bytes[at])))
            ++at;
        if (matches)
            return (BrowserSpan){attrs.bytes + start, at - start};
        if (quote && at < attrs.length)
            ++at;
    }
    return (BrowserSpan){0};
}

static unsigned browser_decode(const unsigned char *bytes, unsigned count, unsigned *length, int entities)
{
    unsigned first = bytes[0];
    *length = 1;
    if (first == '&' && entities)
    {
        unsigned end = 1;
        while (end < count && end <= 12 && bytes[end] != ';' && !browser_space(bytes[end]))
            ++end;
        if (end > 1 && end < count && bytes[end] == ';')
        {
            unsigned code = 0;
            if (bytes[1] == '#')
            {
                unsigned prefix = end > 2 && (bytes[2] | 32) == 'x' ? 3 : 2;
                http_number((const char *)bytes + prefix, end - prefix, prefix == 3 ? 16 : 10, &code);
            }
            else
            {
                static const struct { const char *name; unsigned code; } names[] = {
                    {"amp", '&'}, {"lt", '<'}, {"gt", '>'}, {"quot", '"'}, {"apos", '\''},
                    {"nbsp", ' '}, {"ndash", 0x2013}, {"mdash", 0x2014}, {"hellip", 0x2026},
                };
                for (unsigned index = 0; index < sizeof(names) / sizeof(names[0]); ++index)
                    if (http_equal((const char *)bytes + 1, end - 1, names[index].name))
                    {
                        code = names[index].code;
                        break;
                    }
            }
            if (code)
            {
                *length = end + 1;
                return code;
            }
        }
    }
    if (first < 128)
        return first;
    unsigned size = first >= 0xc2 && first <= 0xdf ? 2 : first >= 0xe0 && first <= 0xef ? 3 :
        first >= 0xf0 && first <= 0xf4 ? 4 : 0;
    if (!size || count < size)
        return 0xfffd;
    unsigned code = first & (0x7fu >> size);
    for (unsigned index = 1; index < size; ++index)
    {
        if ((bytes[index] & 0xc0) != 0x80)
            return 0xfffd;
        code = (code << 6) | (bytes[index] & 0x3f);
    }
    if (code < (size == 2 ? 0x80u : size == 3 ? 0x800u : 0x10000u) ||
        code > 0x10ffff || (code >= 0xd800 && code <= 0xdfff))
        return 0xfffd;
    *length = size;
    return code;
}

static unsigned browser_encode(unsigned char *out, unsigned code)
{
    if (code < 128)
    {
        out[0] = (unsigned char)code;
        return 1;
    }
    unsigned size = code < 0x800 ? 2 : code < 0x10000 ? 3 : 4;
    for (unsigned index = size - 1; index != 0; --index)
    {
        out[index] = (unsigned char)(0x80 | (code & 0x3f));
        code >>= 6;
    }
    out[0] = (unsigned char)(((0xffu << (8 - size)) & 0xff) | code);
    return size;
}

static void browser_flush_word(BrowserLayout *layout)
{
    if (!layout->wordCells)
        return;
    unsigned space = layout->cells && layout->space;
    if (layout->cells + space + layout->wordCells > browser.columns)
    {
        ++layout->row;
        layout->cells = 0;
        space = 0;
    }
    if (layout->row < BrowserLines)
    {
        BrowserLine *line = &browser.lines[layout->row];
        if (!layout->cells)
        {
            line->length = 0;
            line->style = layout->action ? 3 : layout->link ? 2 : layout->heading ? 1 : 0;
            line->link = layout->link;
            line->action = layout->action;
            line->css = layout->css;
        }
        if (space)
            line->text[line->length++] = ' ';
        net_copy((unsigned char *)line->text + line->length, layout->word, layout->wordBytes);
        line->length += layout->wordBytes;
        line->text[line->length] = 0;
        line->cells = layout->cells + space + layout->wordCells;
        browser.lineCount = layout->row + 1;
    }
    layout->cells += space + layout->wordCells;
    layout->wordCells = 0;
    layout->wordBytes = 0;
    layout->space = 0;
}

static void browser_put(BrowserLayout *layout, unsigned code)
{
    if (browser_space(code) || code == 0xa0)
    {
        browser_flush_word(layout);
        layout->space = 1;
    }
    else if (code >= 32 && code != 127 && !(code >= 0x80 && code <= 0x9f))
    {
        if (layout->wordCells == browser.columns)
            browser_flush_word(layout);
        if (code > 0x10ffff || (code >= 0xd800 && code <= 0xdfff))
            code = 0xfffd;
        layout->wordBytes += browser_encode(layout->word + layout->wordBytes, code);
        ++layout->wordCells;
    }
}

static void browser_break(BrowserLayout *layout)
{
    browser_flush_word(layout);
    if (layout->cells)
        ++layout->row;
    layout->cells = 0;
    layout->space = 0;
}

static unsigned browser_reference(BrowserSpan href, char *decoded, unsigned capacity)
{
    unsigned used = 0;
    for (unsigned offset = 0; offset < href.length;)
    {
        unsigned length;
        unsigned ch = browser_decode(href.bytes + offset, href.length - offset, &length, 1);
        if (used == capacity - 1 || ch < 32 || ch >= 127)
            return 0;
        decoded[used++] = (char)ch;
        offset += length;
    }
    decoded[used] = 0;
    return used;
}

static unsigned browser_add_link(BrowserSpan href)
{
    char decoded[BrowserUrlBytes];
    if (browser.linkCount == BrowserLinks || !browser_reference(href, decoded, sizeof(decoded)))
        return 0;
    char *url = browser.links[browser.linkCount];
    if (!boot_browser_resolve_url(browser.url.bytes, decoded, url, BrowserUrlBytes))
        return 0;
    return ++browser.linkCount;
}

static int browser_raw_element(BrowserSpan name)
{
    return browser_tag_is(name, "script") || browser_tag_is(name, "style") ||
        browser_tag_is(name, "template") || browser_tag_is(name, "svg") || browser_tag_is(name, "iframe");
}

static int browser_void_element(BrowserSpan name)
{
    static const char *const elements[] = {"area", "base", "br", "col", "embed", "hr", "img", "input", "link",
        "meta", "param", "source", "track", "wbr"};
    for (unsigned index = 0; index < sizeof(elements) / sizeof(elements[0]); ++index)
        if (browser_tag_is(name, elements[index]))
            return 1;
    return 0;
}

static int browser_same_tag(BrowserSpan a, BrowserSpan b)
{
    if (a.length != b.length)
        return 0;
    for (unsigned index = 0; index < a.length; ++index)
        if ((a.bytes[index] | 32) != (b.bytes[index] | 32))
            return 0;
    return 1;
}

static unsigned browser_raw_content(const unsigned char *body, unsigned end, unsigned offset, BrowserNode *node)
{
    unsigned start = offset;
    for (; offset + 2 < end; ++offset)
    {
        BrowserTag close;
        if (body[offset] == '<' && body[offset + 1] == '/' && browser_read_tag(body, end, offset, &close) &&
            browser_same_tag(close.name, node->name))
        {
            node->text = (BrowserSpan){body + start, offset - start};
            return close.next;
        }
    }
    node->text = (BrowserSpan){body + start, end - start};
    return end;
}

static void browser_parse_document(void)
{
    const unsigned char *body = browser.body;
    unsigned end = browser.bodyLength;
    unsigned parents[BrowserDepth];
    unsigned depth = 0;
    browser.nodeCount = 1;
    browser.mutationCount = 0;
    for (unsigned offset = 0; offset < end && browser.nodeCount < BrowserNodes;)
    {
        if (body[offset] == '<')
        {
            if (offset + 4 <= end && net_equal(body + offset, (const unsigned char *)"<!--", 4))
            {
                offset += 4;
                while (offset + 3 <= end && !net_equal(body + offset, (const unsigned char *)"-->", 3))
                    ++offset;
                offset = offset + 3 <= end ? offset + 3 : end;
                continue;
            }
            if (offset + 2 <= end && body[offset + 1] == '!')
            {
                while (offset < end && body[offset++] != '>')
                    ;
                continue;
            }
            BrowserTag tag;
            if (browser_read_tag(body, end, offset, &tag))
            {
                offset = tag.next;
                if (tag.closing)
                {
                    unsigned match = depth;
                    while (match && !browser_same_tag(browser.nodes[parents[match - 1]].name, tag.name))
                        --match;
                    if (match)
                        while (depth >= match)
                            browser.nodes[parents[--depth]].end = browser.nodeCount;
                    continue;
                }
                unsigned index = browser.nodeCount++;
                BrowserNode *node = &browser.nodes[index];
                *node = (BrowserNode){tag.name, tag.attributes, {0}, browser.nodeCount, 0};
                if (browser_raw_element(tag.name))
                    offset = browser_raw_content(body, end, offset, node);
                else if (!browser_void_element(tag.name) && depth < BrowserDepth)
                    parents[depth++] = index;
                continue;
            }
        }
        unsigned start = offset++;
        while (offset < end && body[offset] != '<')
            ++offset;
        unsigned index = browser.nodeCount++;
        browser.nodes[index] = (BrowserNode){{0}, {0}, {body + start, offset - start}, browser.nodeCount, 0};
    }
    while (depth)
        browser.nodes[parents[--depth]].end = browser.nodeCount;
}

static BrowserSpan browser_mutation(const BrowserNode *node)
{
    if (!node->mutation)
        return (BrowserSpan){0};
    const BrowserMutation *change = &browser.mutations[node->mutation - 1];
    return (BrowserSpan){change->text, change->length};
}

static unsigned browser_js_dom_find(const unsigned char *selector, unsigned length, int byId)
{
    if (!length)
        return 0;
    for (unsigned index = 1; index < browser.nodeCount; ++index)
    {
        const BrowserNode *node = &browser.nodes[index];
        if (!node->name.length)
            continue;
        BrowserSpan id = browser_attribute(node->attributes, "id");
        if (byId ? id.length == length && net_equal(id.bytes, selector, length) :
            browser_css_selects((BrowserSpan){selector, length}, node->name, id, browser_attribute(node->attributes, "class")))
            return index;
    }
    return 0;
}

static unsigned browser_js_dom_read(unsigned element, unsigned char *out, unsigned capacity)
{
    if (!element || element >= browser.nodeCount)
        return 0;
    unsigned end = browser.nodes[element].end;
    unsigned used = 0;
    for (unsigned index = element; index < end && used < capacity;)
    {
        const BrowserNode *node = &browser.nodes[index];
        BrowserSpan changed = browser_mutation(node);
        BrowserSpan text = changed.bytes ? changed : node->text;
        for (unsigned offset = 0; offset < text.length;)
        {
            unsigned bytes;
            unsigned code = browser_decode(text.bytes + offset, text.length - offset, &bytes, !changed.bytes && !node->name.length);
            unsigned char encoded[4];
            unsigned length = browser_encode(encoded, code);
            if (capacity - used < length)
                return used;
            net_copy(out + used, encoded, length);
            used += length;
            offset += bytes;
        }
        index = changed.bytes ? node->end : index + 1;
    }
    return used;
}

static int browser_js_dom_write(unsigned element, const unsigned char *value, unsigned length)
{
    if (!element || element >= browser.nodeCount || length > BrowserMutationBytes)
        return 0;
    BrowserNode *node = &browser.nodes[element];
    if (!node->mutation)
    {
        if (browser.mutationCount == BrowserMutations)
            return 0;
        node->mutation = ++browser.mutationCount;
    }
    BrowserMutation *change = &browser.mutations[node->mutation - 1];
    net_copy(change->text, value, length);
    change->length = length;
    return 1;
}

static BrowserSpan browser_get_asset(BrowserSpan source, unsigned *requests)
{
    static unsigned char asset[BrowserAssetBytes];
    char reference[BrowserUrlBytes];
    if (*requests == BrowserAssets || !browser_reference(source, reference, sizeof(reference)))
        return (BrowserSpan){0};
    ++*requests;
    return (BrowserSpan){asset, boot_browser_fetch_asset(browser.url.bytes, reference, asset, sizeof(asset))};
}

static int browser_script_type(BrowserSpan type)
{
    return !type.length || browser_tag_is(type, "text/javascript") || browser_tag_is(type, "application/javascript");
}

static int browser_run_document(void)
{
    browser_css_reset();
    browser_js_reset();
    unsigned requests = 0;
    int scriptsOk = 1;
    for (unsigned index = 1; index < browser.nodeCount; ++index)
    {
        const BrowserNode *node = &browser.nodes[index];
        if (!node->name.length)
            continue;
        if (browser_tag_is(node->name, "style"))
            browser_css_add(node->text.bytes, node->text.length);
        else if (browser_tag_is(node->name, "link") && browser_tag_is(browser_attribute(node->attributes, "rel"), "stylesheet"))
        {
            BrowserSpan css = browser_get_asset(browser_attribute(node->attributes, "href"), &requests);
            browser_css_add(css.bytes, css.length);
        }
        else if (browser_tag_is(node->name, "script") && browser_script_type(browser_attribute(node->attributes, "type")))
        {
            BrowserSpan src = browser_attribute(node->attributes, "src");
            BrowserSpan script = src.length ? browser_get_asset(src, &requests) : node->text;
            if ((src.length && !script.length) || (script.length && !browser_js_run(script.bytes, script.length)))
                scriptsOk = 0;
        }
    }
    return scriptsOk;
}

static int browser_block(BrowserSpan tag)
{
    static const char *const elements[] = {"p", "br", "div", "section", "li", "tr", "ul", "ol", "blockquote",
        "article", "header", "footer", "main", "nav", "hr", "pre", "button"};
    for (unsigned index = 0; index < sizeof(elements) / sizeof(elements[0]); ++index)
        if (browser_tag_is(tag, elements[index]))
            return 1;
    return 0;
}

static void browser_put_text(BrowserLayout *layout, BrowserSpan text, int entities)
{
    for (unsigned offset = 0; offset < text.length && layout->row < BrowserLines;)
    {
        unsigned length;
        unsigned ch = browser_decode(text.bytes + offset, text.length - offset, &length, entities);
        browser_put(layout, ch);
        offset += length;
    }
}

static void browser_layout_style(BrowserLayout *layout, BrowserCssStyle css, unsigned heading, unsigned link, unsigned action)
{
    if (layout->css.color != css.color || layout->css.background != css.background || layout->css.weight != css.weight ||
        layout->css.align != css.align || layout->heading != heading || layout->link != link || layout->action != action)
        browser_break(layout);
    layout->css = css;
    layout->heading = heading;
    layout->link = link;
    layout->action = action;
}

static void browser_render_nodes(BrowserLayout *layout, unsigned start, unsigned end, BrowserCssStyle inherited,
    unsigned heading, unsigned link, unsigned action)
{
    for (unsigned index = start; index < end && layout->row < BrowserLines;)
    {
        const BrowserNode *node = &browser.nodes[index];
        unsigned current = index;
        index = node->end;
        if (!node->name.length)
        {
            browser_layout_style(layout, inherited, heading, link, action);
            browser_put_text(layout, node->text, 1);
            continue;
        }
        if (browser_tag_is(node->name, "head") || browser_raw_element(node->name))
            continue;
        BrowserCssStyle css = browser_css_apply(node->name, browser_attribute(node->attributes, "id"),
            browser_attribute(node->attributes, "class"), browser_attribute(node->attributes, "style"), inherited);
        if (css.hidden)
            continue;
        if (css.background == BrowserCssUnsetColor)
            css.background = inherited.background;
        if (browser_tag_is(node->name, "html") || browser_tag_is(node->name, "body"))
            browser.background = css.background;
        unsigned title = heading || (node->name.length == 2 && (node->name.bytes[0] | 32) == 'h' &&
            node->name.bytes[1] >= '1' && node->name.bytes[1] <= '6');
        int anchor = browser_tag_is(node->name, "a");
        unsigned target = anchor ? browser_add_link(browser_attribute(node->attributes, "href")) : link;
        unsigned click = browser_js_has_click_handler(current) ? current : action;
        int block = (title && !heading) || anchor || click != action || browser_block(node->name);
        if (block)
            browser_break(layout);
        if (browser_tag_is(node->name, "li"))
        {
            browser_layout_style(layout, css, title, target, click);
            browser_put(layout, '-');
            browser_put(layout, ' ');
        }
        BrowserSpan changed = browser_mutation(node);
        if (changed.bytes)
        {
            browser_layout_style(layout, css, title, target, click);
            browser_put_text(layout, changed, 0);
        }
        else if (current + 1 < index)
            browser_render_nodes(layout, current + 1, index, css, title, target, click);
        if (block)
            browser_break(layout);
    }
}

static void browser_render(void)
{
    BrowserCssStyle initial = browser_css_default();
    BrowserLayout layout = {.css = initial};
    browser.lineCount = 0;
    browser.linkCount = 0;
    browser.background = BrowserCssUnsetColor;
    browser_render_nodes(&layout, 1, browser.nodeCount, initial, 0, 0, 0);
    browser_flush_word(&layout);
}

static void browser_trace_text(const char *text, unsigned length)
{
    __asm__ volatile ("call boot_write_bytes" : : "S"(text), "c"(length) : "memory", "cc");
}

static void browser_trace_link(unsigned row)
{
    char digits[2];
    unsigned length = 1;
    if (row >= 10)
    {
        digits[0] = (char)('0' + row / 10);
        ++length;
    }
    digits[length - 1] = (char)('0' + row % 10);
    browser_trace_text("Browser link row: ", sizeof("Browser link row: ") - 1);
    browser_trace_text(digits, length);
    browser_trace_text("\n", 1);
}

static void browser_trace_page(void)
{
    if (!boot_terminal_reference_qemu())
        return;
    browser_trace_text("Browser URL: ", sizeof("Browser URL: ") - 1);
    browser_trace_text(browser.url.bytes, browser.url.length);
    browser_trace_text("\n", 1);
    for (unsigned index = 0; index < browser.lineCount && index < 24; ++index)
    {
        const BrowserLine *line = &browser.lines[index];
        browser_trace_text("Browser line: ", sizeof("Browser line: ") - 1);
        browser_trace_text(line->text, line->length);
        browser_trace_text("\n", 1);
        if (line->link)
            browser_trace_link(index);
    }
    browser_trace_text("Browser page done\n", sizeof("Browser page done\n") - 1);
}

static int browser_load(const char *address, int remember)
{
    static unsigned char incoming[BrowserBodyBytes];
    BrowserUrlText destination = {0};
    unsigned length;
    const char *error = 0;
    unsigned status = boot_browser_fetch(address, destination.bytes, sizeof(destination.bytes),
        incoming, sizeof(incoming), &length, &error);
    if (!status)
    {
        browser_set_status(error ? error : "Strani ni mogoče odpreti.", 0);
        return 0;
    }
    destination.length = browser_string_length(destination.bytes, sizeof(destination.bytes));
    if (remember && browser.url.length &&
        (destination.length != browser.url.length || !net_equal((const unsigned char *)destination.bytes,
            (const unsigned char *)browser.url.bytes, destination.length)))
    {
        if (browser.historyCount == BrowserHistory)
        {
            for (unsigned index = 1; index < BrowserHistory; ++index)
                browser.history[index - 1] = browser.history[index];
            --browser.historyCount;
        }
        browser.history[browser.historyCount++] = browser.url;
    }
    browser.url = destination;
    browser.bodyLength = length;
    net_copy(browser.body, incoming, length);
    browser.firstRow = 0;
    if (!browser.columns)
        browser.columns = 72;
    browser_parse_document();
    int scriptsOk = browser_run_document();
    browser_render();
    browser_set_status(error ? error : !scriptsOk ? "Skripta ni bila dokončana." :
        browser.lineCount ? 0 : "Stran nima prikazljive vsebine.", status);
    browser_trace_page();
    return 1;
}

int boot_browser_open(const char *url, unsigned length) __asm__("boot_browser_open");
int boot_browser_back(void) __asm__("boot_browser_back");
int boot_browser_follow(unsigned displayRow) __asm__("boot_browser_follow");
int boot_browser_scroll(int delta) __asm__("boot_browser_scroll");
void boot_browser_view(unsigned columns, unsigned visibleRows) __asm__("boot_browser_view");
const char *boot_browser_line(unsigned displayRow) __asm__("boot_browser_line");
const BrowserLine *boot_browser_line_text(unsigned displayRow) __asm__("boot_browser_line_text");
unsigned boot_browser_line_style(unsigned displayRow) __asm__("boot_browser_line_style");
const BrowserPaint *boot_browser_line_paint(unsigned displayRow) __asm__("boot_browser_line_paint");
unsigned boot_browser_background(void) __asm__("boot_browser_background");
const char *boot_browser_url(void) __asm__("boot_browser_url");
const BrowserUrlText *boot_browser_url_text(void) __asm__("boot_browser_url_text");
const char *boot_browser_status(void) __asm__("boot_browser_status");

int boot_browser_open(const char *url, unsigned length)
{
    while (length && browser_space((unsigned char)*url))
    {
        ++url;
        --length;
    }
    while (length && browser_space((unsigned char)url[length - 1]))
        --length;
    if (!length || length >= BrowserUrlBytes)
    {
        browser_set_status("Vnesi veljaven naslov URL.", 0);
        return 0;
    }
    char input[BrowserUrlBytes];
    unsigned prefix = 0;
    if (!(length >= 7 && http_equal(url, 7, "http://")) && !(length >= 8 && http_equal(url, 8, "https://")))
    {
        NetCommandArgument address = {url, length};
        unsigned authorityLength = net_cmd_http_authority_length(address);
        unsigned hostLength = net_cmd_http_part(url, authorityLength, ':');
        unsigned ipv4;
        int numeric = net_cmd_read_ipv4((NetCommandArgument){url, hostLength}, &ipv4);
        const char *scheme = numeric ? "http://" : "https://";
        prefix = numeric ? 7 : 8;
        if (length + prefix >= sizeof(input))
        {
            browser_set_status("Naslov URL je predolg.", 0);
            return 0;
        }
        net_copy((unsigned char *)input, (const unsigned char *)scheme, prefix);
    }
    net_copy((unsigned char *)input + prefix, (const unsigned char *)url, length);
    input[prefix + length] = 0;
    return browser_load(input, 1);
}

int boot_browser_back(void)
{
    if (!browser.historyCount)
    {
        browser_set_status("Ni prejšnje strani.", 0);
        return 0;
    }
    if (!browser_load(browser.history[browser.historyCount - 1].bytes, 0))
        return 0;
    --browser.historyCount;
    return 1;
}

int boot_browser_follow(unsigned displayRow)
{
    const BrowserLine *line = boot_browser_line_text(displayRow);
    if (!line)
        return 0;
    if (line->action)
    {
        browser_js_click(line->action);
        if (!line->link)
        {
            browser_render();
            browser_trace_page();
            return 0;
        }
    }
    return line->link && browser_load(browser.links[line->link - 1], 1);
}

static unsigned browser_scroll_limit(void)
{
    return browser.lineCount > browser.visibleRows ? browser.lineCount - browser.visibleRows : 0;
}

int boot_browser_scroll(int delta)
{
    unsigned before = browser.firstRow;
    unsigned limit = browser_scroll_limit();
    if (delta < 0)
    {
        unsigned distance = 0u - (unsigned)delta;
        browser.firstRow = distance > before ? 0 : before - distance;
    }
    else
        browser.firstRow = (unsigned)delta > limit - before ? limit : before + (unsigned)delta;
    return browser.firstRow != before;
}

void boot_browser_view(unsigned columns, unsigned visibleRows)
{
    if (columns > BrowserColumns)
        columns = BrowserColumns;
    if (columns < 12)
        columns = 12;
    if (columns != browser.columns)
    {
        browser.columns = columns;
        browser_render();
    }
    browser.visibleRows = visibleRows ? visibleRows : 1;
    unsigned limit = browser_scroll_limit();
    if (browser.firstRow > limit)
        browser.firstRow = limit;
}

const BrowserLine *boot_browser_line_text(unsigned displayRow)
{
    if (displayRow >= browser.visibleRows || displayRow >= BrowserLines ||
        browser.firstRow + displayRow >= browser.lineCount)
        return 0;
    return &browser.lines[browser.firstRow + displayRow];
}

const char *boot_browser_line(unsigned displayRow)
{
    const BrowserLine *line = boot_browser_line_text(displayRow);
    return line ? line->text : 0;
}

unsigned boot_browser_line_style(unsigned displayRow)
{
    const BrowserLine *line = boot_browser_line_text(displayRow);
    return line ? line->style : 0;
}

const BrowserPaint *boot_browser_line_paint(unsigned displayRow)
{
    static BrowserPaint paint;
    const BrowserLine *line = boot_browser_line_text(displayRow);
    if (!line)
        return 0;
    unsigned spare = line->cells < browser.columns ? browser.columns - line->cells : 0;
    paint = (BrowserPaint){line->css.background, line->css.color,
        line->css.align == BrowserCssAlignRight ? spare : line->css.align == BrowserCssAlignCenter ? spare / 2 : 0,
        line->css.weight == BrowserCssWeightBold};
    return &paint;
}

unsigned boot_browser_background(void) { return browser.url.length ? browser.background : BrowserCssUnsetColor; }

const char *boot_browser_url(void) { return browser.url.bytes; }
const BrowserUrlText *boot_browser_url_text(void) { return browser.url.length ? &browser.url : 0; }
const char *boot_browser_status(void) { return browser.status[0] ? browser.status : "Vnesi domeno ali naslov IP."; }
