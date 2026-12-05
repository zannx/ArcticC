/* The text renderer consumes a bounded subset of the author cascade. */
#define BrowserCssUnsetColor 0xffffffffu

enum
{
    BrowserCssNameBytes = 48,
    BrowserCssSelectorClasses = 4,
    BrowserCssMaxRules = 96,
    BrowserCssMaxSourceBytes = 16384,
    BrowserCssWeightNormal = 0,
    BrowserCssWeightBold = 1,
    BrowserCssAlignLeft = 0,
    BrowserCssAlignCenter = 1,
    BrowserCssAlignRight = 2,
    BrowserCssVisible = 0,
    BrowserCssHidden = 1,
};

typedef struct BrowserCssStyle
{
    unsigned color, background, weight, align, hidden;
} BrowserCssStyle;

enum BrowserCssProperty
{
    BrowserCssColorProperty,
    BrowserCssBackgroundProperty,
    BrowserCssWeightProperty,
    BrowserCssAlignProperty,
    BrowserCssDisplayProperty,
    BrowserCssPropertyCount,
};

typedef struct BrowserCssName
{
    unsigned length;
    unsigned char bytes[BrowserCssNameBytes];
} BrowserCssName;

typedef struct BrowserCssSelector
{
    BrowserCssName tag, id, classes[BrowserCssSelectorClasses];
    unsigned classCount;
    unsigned specificity;
} BrowserCssSelector;

typedef struct BrowserCssDeclarations
{
    unsigned values[BrowserCssPropertyCount];
    unsigned present;
    unsigned important;
} BrowserCssDeclarations;

typedef struct BrowserCssRule
{
    BrowserCssSelector selector;
    BrowserCssDeclarations declarations;
} BrowserCssRule;

static BrowserCssRule browserCssRules[BrowserCssMaxRules];
static unsigned browserCssRuleCount;
static unsigned char browserCssSource[BrowserCssMaxSourceBytes];

static int browser_css_space(unsigned ch)
{
    return ch == ' ' || (ch >= '\t' && ch <= '\r');
}

static unsigned browser_css_lower(unsigned ch)
{
    return ch >= 'A' && ch <= 'Z' ? ch + ('a' - 'A') : ch;
}

static int browser_css_is(BrowserSpan span, const char *lower)
{
    unsigned at = 0;
    while (at < span.length && lower[at] && browser_css_lower(span.bytes[at]) == (unsigned char)lower[at])
        ++at;
    return at == span.length && lower[at] == 0;
}

static BrowserSpan browser_css_slice(BrowserSpan span, unsigned start, unsigned end)
{
    return (BrowserSpan){span.bytes ? span.bytes + start : 0, end - start};
}

static BrowserSpan browser_css_trim(BrowserSpan span)
{
    unsigned start = 0;
    while (start < span.length && browser_css_space(span.bytes[start]))
        ++start;
    while (span.length > start && browser_css_space(span.bytes[span.length - 1]))
        --span.length;
    return browser_css_slice(span, start, span.length);
}

static BrowserSpan browser_css_without_comments(BrowserSpan span)
{
    unsigned source = 0, used = 0, quote = 0;
    if (span.length > sizeof(browserCssSource))
        span.length = sizeof(browserCssSource);
    while (source < span.length)
    {
        unsigned ch = span.bytes[source++];
        if (quote)
        {
            browserCssSource[used++] = (unsigned char)ch;
            if (ch == '\\' && source < span.length)
                browserCssSource[used++] = span.bytes[source++];
            else if (ch == quote)
                quote = 0;
        }
        else if (ch == '/' && source < span.length && span.bytes[source] == '*')
        {
            ++source;
            while (source + 1 < span.length && (span.bytes[source] != '*' || span.bytes[source + 1] != '/'))
                ++source;
            if (source + 1 >= span.length)
                break;
            source += 2;
            browserCssSource[used++] = ' ';
        }
        else
        {
            if (ch == '\'' || ch == '"')
                quote = ch;
            browserCssSource[used++] = (unsigned char)ch;
        }
    }
    return (BrowserSpan){browserCssSource, used};
}

/* Find a separator outside quoted strings and component-value groups. */
static unsigned browser_css_separator(BrowserSpan span, unsigned start, const char *separators)
{
    unsigned quote = 0, parens = 0, brackets = 0, braces = 0;
    for (unsigned at = start; at < span.length; ++at)
    {
        unsigned ch = span.bytes[at];
        if (ch == '\\' && at + 1 < span.length)
        {
            ++at;
            continue;
        }
        if (quote)
        {
            if (ch == quote)
                quote = 0;
            continue;
        }
        if (ch == '\'' || ch == '"')
        {
            quote = ch;
            continue;
        }
        if (!parens && !brackets && !braces)
            for (const char *candidate = separators; *candidate; ++candidate)
                if (ch == (unsigned char)*candidate)
                    return at;
        if (ch == '(')
            ++parens;
        else if (ch == ')' && parens)
            --parens;
        else if (ch == '[')
            ++brackets;
        else if (ch == ']' && brackets)
            --brackets;
        else if (ch == '{')
            ++braces;
        else if (ch == '}' && braces)
            --braces;
    }
    return span.length;
}

static int browser_css_name_char(unsigned ch)
{
    unsigned lower = browser_css_lower(ch);
    return (lower >= 'a' && lower <= 'z') || (ch >= '0' && ch <= '9') || ch == '-' || ch == '_' || ch >= 128;
}

static int browser_css_name(BrowserSpan span, unsigned *at, BrowserCssName *name)
{
    unsigned start = *at;
    while (*at < span.length && browser_css_name_char(span.bytes[*at]))
        ++*at;
    unsigned length = *at - start;
    if (!length || length > sizeof(name->bytes))
        return 0;
    name->length = length;
    for (unsigned index = 0; index < length; ++index)
        name->bytes[index] = span.bytes[start + index];
    return 1;
}

static int browser_css_parse_selector(BrowserSpan text, BrowserCssSelector *out)
{
    BrowserCssSelector selector = {0};
    text = browser_css_trim(text);
    if (!text.length)
        return 0;
    unsigned at = 0;
    if (text.bytes[at] == '*')
        ++at;
    else if (browser_css_name_char(text.bytes[at]))
    {
        if (!browser_css_name(text, &at, &selector.tag))
            return 0;
        ++selector.specificity;
    }
    while (at < text.length)
    {
        unsigned part = text.bytes[at++];
        if (part == '#' && !selector.id.length && browser_css_name(text, &at, &selector.id))
            selector.specificity += 256;
        else if (part == '.' && selector.classCount < BrowserCssSelectorClasses &&
            browser_css_name(text, &at, &selector.classes[selector.classCount]))
        {
            ++selector.classCount;
            selector.specificity += 16;
        }
        else
            return 0;
    }
    *out = selector;
    return 1;
}

static int browser_css_name_matches(const BrowserCssName *name, BrowserSpan value, int matchTag)
{
    if (name->length != value.length)
        return 0;
    for (unsigned index = 0; index < value.length; ++index)
    {
        unsigned left = name->bytes[index], right = value.bytes[index];
        if (matchTag ? browser_css_lower(left) != browser_css_lower(right) : left != right)
            return 0;
    }
    return 1;
}

static int browser_css_matches(const BrowserCssSelector *selector, BrowserSpan tag, BrowserSpan id, BrowserSpan classes)
{
    if ((selector->tag.length && !browser_css_name_matches(&selector->tag, tag, 1)) ||
        (selector->id.length && !browser_css_name_matches(&selector->id, id, 0)))
        return 0;
    for (unsigned index = 0; index < selector->classCount; ++index)
    {
        int found = 0;
        for (unsigned at = 0; at < classes.length;)
        {
            while (at < classes.length && browser_css_space(classes.bytes[at]))
                ++at;
            unsigned start = at;
            while (at < classes.length && !browser_css_space(classes.bytes[at]))
                ++at;
            if (browser_css_name_matches(&selector->classes[index], browser_css_slice(classes, start, at), 0))
            {
                found = 1;
                break;
            }
        }
        if (!found)
            return 0;
    }
    return 1;
}

static int browser_css_selects(BrowserSpan text, BrowserSpan tag, BrowserSpan id, BrowserSpan classes)
{
    for (unsigned at = 0; at < text.length;)
    {
        unsigned end = browser_css_separator(text, at, ",");
        BrowserCssSelector selector;
        if (browser_css_parse_selector(browser_css_slice(text, at, end), &selector) &&
            browser_css_matches(&selector, tag, id, classes))
            return 1;
        at = end + 1;
    }
    return 0;
}

static int browser_css_digits(BrowserSpan span, unsigned base, unsigned maximum, unsigned *result)
{
    if (!span.length)
        return 0;
    unsigned number = 0;
    for (unsigned at = 0; at < span.length; ++at)
    {
        unsigned ch = browser_css_lower(span.bytes[at]);
        unsigned digit = ch >= '0' && ch <= '9' ? ch - '0' : ch >= 'a' && ch <= 'f' ? ch - 'a' + 10 : base;
        if (digit >= base || digit > maximum || number > (maximum - digit) / base)
            return 0;
        number = number * base + digit;
    }
    *result = number;
    return 1;
}

static int browser_css_rgb(BrowserSpan span, unsigned *result)
{
    if (span.length < 6 || !browser_css_is(browser_css_slice(span, 0, 3), "rgb") ||
        span.bytes[3] != '(' || span.bytes[span.length - 1] != ')')
        return 0;
    span = browser_css_slice(span, 4, span.length - 1);
    unsigned rgb = 0;
    int commas = 0;
    for (unsigned index = 0; index < 3; ++index)
    {
        span = browser_css_trim(span);
        unsigned end = 0;
        while (end < span.length && !browser_css_space(span.bytes[end]) && span.bytes[end] != ',')
            ++end;
        unsigned percent = end && span.bytes[end - 1] == '%';
        unsigned value;
        if (!browser_css_digits(browser_css_slice(span, 0, end - percent), 10, percent ? 100 : 255, &value))
            return 0;
        if (percent)
            value = (value * 255 + 50) / 100;
        rgb = (rgb << 8) | value;
        span = browser_css_trim(browser_css_slice(span, end, span.length));
        if (index < 2)
        {
            if (!span.length)
                return 0;
            if (!index)
                commas = span.bytes[0] == ',';
            else if ((span.bytes[0] == ',') != commas)
                return 0;
            if (commas)
                span = browser_css_slice(span, 1, span.length);
        }
    }
    if (span.length)
        return 0;
    *result = rgb;
    return 1;
}

static int browser_css_color(BrowserSpan span, unsigned *result)
{
    if (span.length && span.bytes[0] == '#')
    {
        unsigned color;
        BrowserSpan digits = browser_css_slice(span, 1, span.length);
        if ((digits.length != 3 && digits.length != 6) || !browser_css_digits(digits, 16, 0xffffff, &color))
            return 0;
        if (digits.length == 3)
            color = ((color >> 8) * 0x110000) | ((color >> 4 & 15) * 0x1100) | ((color & 15) * 0x11);
        *result = color;
        return 1;
    }
    static const struct { const char *name; unsigned rgb; } colors[] = {
        {"black", 0x000000}, {"white", 0xffffff}, {"silver", 0xc0c0c0}, {"gray", 0x808080},
        {"grey", 0x808080}, {"red", 0xff0000}, {"maroon", 0x800000}, {"blue", 0x0000ff},
        {"navy", 0x000080}, {"green", 0x008000}, {"lime", 0x00ff00}, {"olive", 0x808000},
        {"yellow", 0xffff00}, {"purple", 0x800080}, {"rebeccapurple", 0x663399}, {"fuchsia", 0xff00ff},
        {"aqua", 0x00ffff}, {"teal", 0x008080}, {"orange", 0xffa500}, {"magenta", 0xff00ff}, {"cyan", 0x00ffff},
    };
    for (unsigned index = 0; index < sizeof(colors) / sizeof(colors[0]); ++index)
        if (browser_css_is(span, colors[index].name))
        {
            *result = colors[index].rgb;
            return 1;
        }
    return browser_css_rgb(span, result);
}

static unsigned browser_css_property(BrowserSpan name, BrowserSpan value, unsigned *parsed)
{
    if (browser_css_is(name, "color") && browser_css_color(value, parsed))
        return BrowserCssColorProperty;
    if (browser_css_is(name, "background-color") || browser_css_is(name, "background"))
    {
        if (browser_css_is(value, "transparent"))
        {
            *parsed = BrowserCssUnsetColor;
            return BrowserCssBackgroundProperty;
        }
        if (browser_css_color(value, parsed))
            return BrowserCssBackgroundProperty;
    }
    if (browser_css_is(name, "font-weight"))
    {
        unsigned weight;
        if (browser_css_is(value, "normal") || browser_css_is(value, "lighter"))
            *parsed = BrowserCssWeightNormal;
        else if (browser_css_is(value, "bold") || browser_css_is(value, "bolder"))
            *parsed = BrowserCssWeightBold;
        else if (browser_css_digits(value, 10, 1000, &weight) && weight)
            *parsed = weight >= 600 ? BrowserCssWeightBold : BrowserCssWeightNormal;
        else
            return BrowserCssPropertyCount;
        return BrowserCssWeightProperty;
    }
    if (browser_css_is(name, "text-align"))
    {
        if (browser_css_is(value, "left") || browser_css_is(value, "start"))
            *parsed = BrowserCssAlignLeft;
        else if (browser_css_is(value, "right") || browser_css_is(value, "end"))
            *parsed = BrowserCssAlignRight;
        else if (browser_css_is(value, "center"))
            *parsed = BrowserCssAlignCenter;
        else
            return BrowserCssPropertyCount;
        return BrowserCssAlignProperty;
    }
    if (browser_css_is(name, "display"))
    {
        if (browser_css_is(value, "none"))
            *parsed = BrowserCssHidden;
        else if (browser_css_is(value, "block") || browser_css_is(value, "inline") ||
            browser_css_is(value, "inline-block") || browser_css_is(value, "list-item") ||
            browser_css_is(value, "flex") || browser_css_is(value, "grid") || browser_css_is(value, "table") ||
            browser_css_is(value, "contents"))
            *parsed = BrowserCssVisible;
        else
            return BrowserCssPropertyCount;
        return BrowserCssDisplayProperty;
    }
    return BrowserCssPropertyCount;
}

static BrowserCssDeclarations browser_css_declarations(BrowserSpan text)
{
    BrowserCssDeclarations declarations = {0};
    for (unsigned at = 0; at < text.length;)
    {
        unsigned end = browser_css_separator(text, at, ";");
        BrowserSpan declaration = browser_css_slice(text, at, end);
        at = end + 1;
        unsigned colon = browser_css_separator(declaration, 0, ":");
        if (colon == declaration.length)
            continue;
        BrowserSpan name = browser_css_trim(browser_css_slice(declaration, 0, colon));
        BrowserSpan value = browser_css_trim(browser_css_slice(declaration, colon + 1, declaration.length));
        unsigned bang = browser_css_separator(value, 0, "!");
        int important = bang < value.length;
        if (important)
        {
            if (!browser_css_is(browser_css_trim(browser_css_slice(value, bang + 1, value.length)), "important"))
                continue;
            value = browser_css_trim(browser_css_slice(value, 0, bang));
        }
        unsigned parsed;
        unsigned property = browser_css_property(name, value, &parsed);
        if (property == BrowserCssPropertyCount)
            continue;
        unsigned flag = 1u << property;
        if (!important && (declarations.important & flag))
            continue;
        declarations.values[property] = parsed;
        declarations.present |= flag;
        if (important)
            declarations.important |= flag;
    }
    return declarations;
}

static BrowserCssStyle browser_css_default(void)
{
    return (BrowserCssStyle){BrowserCssUnsetColor, BrowserCssUnsetColor, BrowserCssWeightNormal,
        BrowserCssAlignLeft, BrowserCssVisible};
}

static void browser_css_reset(void)
{
    browserCssRuleCount = 0;
}

static void browser_css_add(const unsigned char *text, unsigned length)
{
    BrowserSpan source = browser_css_without_comments((BrowserSpan){text, length});
    for (unsigned at = 0; at < source.length && browserCssRuleCount < BrowserCssMaxRules;)
    {
        unsigned begin = browser_css_separator(source, at, "{;}");
        if (begin == source.length)
            return;
        unsigned prelude = at;
        at = begin + 1;
        if (source.bytes[begin] != '{')
            continue;
        unsigned end = browser_css_separator(source, at, "}");
        if (end == source.length)
            return;
        BrowserSpan selectors = browser_css_trim(browser_css_slice(source, prelude, begin));
        BrowserSpan properties = browser_css_slice(source, at, end);
        at = end + 1;
        if (!selectors.length || selectors.bytes[0] == '@')
            continue;
        BrowserCssDeclarations declarations = browser_css_declarations(properties);
        if (!declarations.present)
            continue;
        for (unsigned start = 0; start < selectors.length && browserCssRuleCount < BrowserCssMaxRules;)
        {
            unsigned limit = browser_css_separator(selectors, start, ",");
            BrowserCssRule *rule = &browserCssRules[browserCssRuleCount];
            if (browser_css_parse_selector(browser_css_slice(selectors, start, limit), &rule->selector))
            {
                rule->declarations = declarations;
                ++browserCssRuleCount;
            }
            start = limit + 1;
        }
    }
}

static void browser_css_cascade(const BrowserCssDeclarations *decls, unsigned specificity, unsigned *ranks, unsigned *values)
{
    for (unsigned property = 0; property < BrowserCssPropertyCount; ++property)
    {
        unsigned bit = 1u << property;
        if (!(decls->present & bit))
            continue;
        unsigned rank = 1 + specificity + ((decls->important & bit) ? 4096 : 0);
        if (rank >= ranks[property])
        {
            ranks[property] = rank;
            values[property] = decls->values[property];
        }
    }
}

static BrowserCssStyle browser_css_apply(BrowserSpan tag, BrowserSpan id, BrowserSpan classes, BrowserSpan inlineCss,
    BrowserCssStyle inherited)
{
    unsigned ranks[BrowserCssPropertyCount] = {0};
    unsigned values[BrowserCssPropertyCount] = {inherited.color, BrowserCssUnsetColor, inherited.weight,
        inherited.align, BrowserCssVisible};
    for (unsigned index = 0; index < browserCssRuleCount; ++index)
    {
        const BrowserCssRule *rule = &browserCssRules[index];
        if (browser_css_matches(&rule->selector, tag, id, classes))
            browser_css_cascade(&rule->declarations, rule->selector.specificity, ranks, values);
    }
    if (inlineCss.length)
    {
        BrowserCssDeclarations declarations = browser_css_declarations(browser_css_without_comments(inlineCss));
        browser_css_cascade(&declarations, 1024, ranks, values);
    }
    return (BrowserCssStyle){values[BrowserCssColorProperty], values[BrowserCssBackgroundProperty],
        values[BrowserCssWeightProperty], values[BrowserCssAlignProperty],
        inherited.hidden || values[BrowserCssDisplayProperty]};
}
