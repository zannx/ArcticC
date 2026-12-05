/* The browser executes a bounded subset of JavaScript. The only host objects
   are the document and its element handles. Pages cannot call OS services. */
enum
{
    BrowserJsValueBytes = 256,
    BrowserJsNameBytes = 32,
    BrowserJsVariables = 32,
    BrowserJsCallbacks = 16,
    BrowserJsCallbackBytes = 512,
    BrowserJsScriptBytes = 16384,
    BrowserJsScriptTokens = 4096,
    BrowserJsPageTokens = 16000,
    BrowserJsDepth = 20,
};

static unsigned browser_js_dom_find(const unsigned char *selector, unsigned length, int byId);
static unsigned browser_js_dom_read(unsigned element, unsigned char *out, unsigned capacity);
static int browser_js_dom_write(unsigned element, const unsigned char *value, unsigned length);

typedef enum BrowserJsType
{
    BrowserJsUndefined, BrowserJsNull, BrowserJsBoolean, BrowserJsInteger,
    BrowserJsString, BrowserJsDocument, BrowserJsElement,
} BrowserJsType;

typedef struct BrowserJsValue
{
    BrowserJsType type;
    int number;
    unsigned length;
    unsigned char bytes[BrowserJsValueBytes];
} BrowserJsValue;

typedef struct BrowserJsVariable
{
    unsigned char name[BrowserJsNameBytes];
    unsigned length;
    int constant, isVar;
    BrowserJsValue value;
} BrowserJsVariable;

typedef struct BrowserJsCallback
{
    unsigned element;
    unsigned length;
    unsigned char source[BrowserJsCallbackBytes];
} BrowserJsCallback;

static struct
{
    unsigned variables, callbacks, budget;
    BrowserJsVariable variable[BrowserJsVariables];
    BrowserJsCallback callback[BrowserJsCallbacks];
} browserJs;

typedef enum BrowserJsTokenKind
{
    BrowserJsEnd = 0, BrowserJsName = 256, BrowserJsNumber, BrowserJsQuoted,
    BrowserJsEqual, BrowserJsNotEqual, BrowserJsStrictEqual, BrowserJsStrictNotEqual,
    BrowserJsLessEqual, BrowserJsGreaterEqual, BrowserJsAnd, BrowserJsOr,
    BrowserJsAddAssign, BrowserJsSubAssign, BrowserJsIncrement, BrowserJsDecrement, BrowserJsArrow,
} BrowserJsTokenKind;

typedef struct BrowserJsToken
{
    const unsigned char *text;
    unsigned length;
    int kind;
    int newline;
} BrowserJsToken;

typedef struct BrowserJsParser
{
    const unsigned char *next, *end;
    BrowserJsToken token;
    unsigned tokens, depth, scope;
    int failed, event, returned;
} BrowserJsParser;

typedef enum BrowserJsReference
{
    BrowserJsNoReference, BrowserJsVariableReference, BrowserJsTextReference,
} BrowserJsReference;

typedef struct BrowserJsExpression
{
    BrowserJsValue value;
    BrowserJsReference reference;
    unsigned slot;
} BrowserJsExpression;

static void browser_js_copy(unsigned char *out, const unsigned char *in, unsigned length)
{
    while (length--)
        *out++ = *in++;
}

static int browser_js_equal(const unsigned char *left, const unsigned char *right, unsigned length)
{
    while (length--)
        if (*left++ != *right++)
            return 0;
    return 1;
}

static int browser_js_literal(const unsigned char *text, unsigned length, const char *literal)
{
    for (unsigned index = 0; index < length; ++index)
        if (!literal[index] || text[index] != (unsigned char)literal[index])
            return 0;
    return !literal[length];
}

static int browser_js_alpha(unsigned char ch)
{
    if (ch == '_')
        return 1;
    ch |= 32;
    return (ch >= 'a' && ch <= 'z') || ch == '$';
}

static int browser_js_digit(unsigned char ch)
{
    return ch >= '0' && ch <= '9';
}

static int browser_js_hex(unsigned char ch)
{
    if (browser_js_digit(ch))
        return ch - '0';
    ch |= 32;
    return ch >= 'a' && ch <= 'f' ? ch - 'a' + 10 : -1;
}

static int browser_js_space(unsigned char ch)
{
    return ch == ' ' || (ch >= '\t' && ch <= '\r');
}

static int browser_js_fail(BrowserJsParser *parser)
{
    parser->failed = 1;
    return 0;
}

static void browser_js_next(BrowserJsParser *parser)
{
    const unsigned char *cursor = parser->next;
    const unsigned char *end = parser->end;
    int newline = 0;
    while (cursor < end)
    {
        if (browser_js_space(*cursor))
        {
            newline |= *cursor == '\n' || *cursor == '\r';
            ++cursor;
        }
        else if (end - cursor > 1 && cursor[0] == '/' && cursor[1] == '/')
        {
            cursor += 2;
            while (cursor < end && *cursor != '\n' && *cursor != '\r')
                ++cursor;
        }
        else if (end - cursor > 1 && cursor[0] == '/' && cursor[1] == '*')
        {
            cursor += 2;
            while (end - cursor > 1 && (cursor[0] != '*' || cursor[1] != '/'))
            {
                newline |= *cursor == '\n' || *cursor == '\r';
                ++cursor;
            }
            if (end - cursor < 2)
            {
                browser_js_fail(parser);
                cursor = end;
                break;
            }
            cursor += 2;
        }
        else
            break;
    }
    const unsigned char *begin = cursor;
    int kind = BrowserJsEnd;
    if (cursor < end && !parser->failed)
    {
        if (!parser->tokens)
            browser_js_fail(parser);
        else
        {
            --parser->tokens;
            unsigned char ch = *cursor++;
            kind = ch;
            if (browser_js_alpha(ch))
            {
                kind = BrowserJsName;
                while (cursor < end && (browser_js_alpha(*cursor) || browser_js_digit(*cursor)))
                    ++cursor;
            }
            else if (browser_js_digit(ch))
            {
                kind = BrowserJsNumber;
                if (ch == '0' && cursor < end && (*cursor | 32) == 'x')
                {
                    ++cursor;
                    while (cursor < end && browser_js_hex(*cursor) >= 0)
                        ++cursor;
                }
                else
                    while (cursor < end && browser_js_digit(*cursor))
                        ++cursor;
            }
            else if (ch == '\'' || ch == '"')
            {
                kind = BrowserJsQuoted;
                while (cursor < end && *cursor != ch && *cursor != '\r' && *cursor != '\n')
                {
                    if (*cursor++ == '\\' && cursor < end)
                    {
                        if (*cursor++ == '\r' && cursor < end && *cursor == '\n')
                            ++cursor;
                    }
                }
                if (cursor == end || *cursor++ != ch)
                    browser_js_fail(parser);
            }
            else if (cursor < end)
            {
                unsigned char following = *cursor;
                if (following == '=')
                {
                    switch (ch)
                    {
                    case '=': kind = BrowserJsEqual; break;
                    case '!': kind = BrowserJsNotEqual; break;
                    case '<': kind = BrowserJsLessEqual; break;
                    case '>': kind = BrowserJsGreaterEqual; break;
                    case '+': kind = BrowserJsAddAssign; break;
                    case '-': kind = BrowserJsSubAssign; break;
                    }
                    if (kind != ch)
                    {
                        ++cursor;
                        if ((ch == '=' || ch == '!') && cursor < end && *cursor == '=')
                        {
                            kind = ch == '=' ? BrowserJsStrictEqual : BrowserJsStrictNotEqual;
                            ++cursor;
                        }
                    }
                }
                else if (ch == '=' && following == '>')
                {
                    kind = BrowserJsArrow;
                    ++cursor;
                }
                else if (ch == following)
                {
                    switch (ch)
                    {
                    case '+': kind = BrowserJsIncrement; break;
                    case '-': kind = BrowserJsDecrement; break;
                    case '&': kind = BrowserJsAnd; break;
                    case '|': kind = BrowserJsOr; break;
                    }
                    if (kind != ch)
                        ++cursor;
                }
            }
        }
    }
    parser->next = cursor;
    parser->token = (BrowserJsToken){begin, (unsigned)(cursor - begin), parser->failed ? BrowserJsEnd : kind, newline};
}

static int browser_js_take(BrowserJsParser *parser, int kind)
{
    if (parser->token.kind != kind)
        return 0;
    browser_js_next(parser);
    return 1;
}

static int browser_js_need(BrowserJsParser *parser, int kind)
{
    return browser_js_take(parser, kind) || browser_js_fail(parser);
}

static int browser_js_word(BrowserJsToken token, const char *word)
{
    return token.kind == BrowserJsName && browser_js_literal(token.text, token.length, word);
}

static int browser_js_take_word(BrowserJsParser *parser, const char *word)
{
    return browser_js_word(parser->token, word) && browser_js_take(parser, BrowserJsName);
}

static int browser_js_enter(BrowserJsParser *parser)
{
    if (parser->depth == BrowserJsDepth)
        return browser_js_fail(parser);
    ++parser->depth;
    return 1;
}

static int browser_js_find_variable(BrowserJsToken name)
{
    for (unsigned index = browserJs.variables; index; --index)
    {
        const BrowserJsVariable *variable = &browserJs.variable[index - 1];
        if (variable->length == name.length && browser_js_equal(variable->name, name.text, name.length))
            return (int)(index - 1);
    }
    return -1;
}

static void browser_js_scalar(BrowserJsValue *value, BrowserJsType type, int number)
{
    value->type = type;
    value->number = number;
    value->length = 0;
}

static int browser_js_append(BrowserJsValue *value, unsigned char byte)
{
    if (value->length == sizeof(value->bytes))
        return 0;
    value->bytes[value->length++] = byte;
    return 1;
}

static int browser_js_append_utf8(BrowserJsValue *value, unsigned code)
{
    if (code < 0x80)
        return browser_js_append(value, (unsigned char)code);
    if (code < 0x800)
        return browser_js_append(value, (unsigned char)(0xc0 | (code >> 6))) &&
            browser_js_append(value, (unsigned char)(0x80 | (code & 63)));
    if (code >= 0xd800 && code <= 0xdfff)
        return 0;
    if (code >= 0x10000 && !browser_js_append(value, (unsigned char)(0xf0 | (code >> 18))))
        return 0;
    return browser_js_append(value, (unsigned char)((code < 0x10000 ? 0xe0 : 0x80) | ((code >> 12) & 63))) &&
        browser_js_append(value, (unsigned char)(0x80 | ((code >> 6) & 63))) &&
        browser_js_append(value, (unsigned char)(0x80 | (code & 63)));
}

static int browser_js_escape_hex(const unsigned char **cursor, const unsigned char *end, unsigned digits, unsigned *code)
{
    *code = 0;
    if (end - *cursor < (int)digits)
        return 0;
    while (digits--)
    {
        int digit = browser_js_hex(*(*cursor)++);
        if (digit < 0)
            return 0;
        *code = (*code << 4) + (unsigned)digit;
    }
    return 1;
}

static int browser_js_quoted(BrowserJsToken token, BrowserJsValue *value)
{
    const unsigned char *cursor = token.text + 1;
    const unsigned char *end = token.text + token.length - 1;
    browser_js_scalar(value, BrowserJsString, 0);
    while (cursor < end)
    {
        unsigned char ch = *cursor++;
        if (ch == '\\')
        {
            if (cursor == end)
                return 0;
            ch = *cursor++;
            switch (ch)
            {
            case 'b': ch = '\b'; break;
            case 'f': ch = '\f'; break;
            case 'n': ch = '\n'; break;
            case 'r': ch = '\r'; break;
            case 't': ch = '\t'; break;
            case 'v': ch = '\v'; break;
            case '0': ch = 0; break;
            case '\r':
                if (cursor < end && *cursor == '\n')
                    ++cursor;
                /* Fall through for a line continuation. */
            case '\n': continue;
            case 'x': case 'u':
            {
                unsigned code;
                if (!browser_js_escape_hex(&cursor, end, ch == 'u' ? 4 : 2, &code))
                    return 0;
                if (code >= 0xd800 && code <= 0xdbff && end - cursor >= 6 && cursor[0] == '\\' && cursor[1] == 'u')
                {
                    unsigned low;
                    cursor += 2;
                    if (!browser_js_escape_hex(&cursor, end, 4, &low) || low < 0xdc00 || low > 0xdfff)
                        return 0;
                    code = 0x10000 + ((code - 0xd800) << 10) + low - 0xdc00;
                }
                if (!browser_js_append_utf8(value, code))
                    return 0;
                continue;
            }
            }
        }
        if (!browser_js_append(value, ch))
            return 0;
    }
    return 1;
}

static int browser_js_read_integer(const unsigned char *text, unsigned length, int *out)
{
    unsigned offset = 0;
    int negative = 0;
    if (length && (text[0] == '-' || text[0] == '+'))
    {
        negative = text[0] == '-';
        ++offset;
    }
    unsigned base = 10;
    if (length - offset >= 2 && text[offset] == '0' && (text[offset + 1] | 32) == 'x')
    {
        base = 16;
        offset += 2;
    }
    if (offset >= length)
        return 0;
    unsigned value = 0;
    unsigned limit = 2147483647u + (unsigned)negative;
    for (; offset < length; ++offset)
    {
        int digit = browser_js_hex(text[offset]);
        if (digit < 0 || (unsigned)digit >= base || value > (limit - (unsigned)digit) / base)
            return 0;
        value = value * base + (unsigned)digit;
    }
    *out = negative && value == 2147483648u ? (-2147483647 - 1) : negative ? -(int)value : (int)value;
    return 1;
}

static int browser_js_integer(const BrowserJsValue *value, int *out)
{
    if (value->type == BrowserJsInteger || value->type == BrowserJsBoolean || value->type == BrowserJsNull)
    {
        *out = value->number;
        return 1;
    }
    if (value->type != BrowserJsString)
        return 0;
    unsigned first = 0, last = value->length;
    while (first < last && browser_js_space(value->bytes[first]))
        ++first;
    while (last > first && browser_js_space(value->bytes[last - 1]))
        --last;
    if (first < last)
        return browser_js_read_integer(value->bytes + first, last - first, out);
    *out = 0;
    return 1;
}

static void browser_js_make_string(BrowserJsValue *value, const char *text, unsigned length)
{
    browser_js_scalar(value, BrowserJsString, 0);
    browser_js_copy(value->bytes, (const unsigned char *)text, length);
    value->length = length;
}

static void browser_js_stringify(BrowserJsValue *value)
{
    switch (value->type)
    {
    case BrowserJsString: return;
    case BrowserJsUndefined: browser_js_make_string(value, "undefined", sizeof("undefined") - 1); return;
    case BrowserJsNull: browser_js_make_string(value, "null", sizeof("null") - 1); return;
    case BrowserJsBoolean:
        if (value->number)
            browser_js_make_string(value, "true", sizeof("true") - 1);
        else
            browser_js_make_string(value, "false", sizeof("false") - 1);
        return;
    case BrowserJsDocument: browser_js_make_string(value, "[object Document]", sizeof("[object Document]") - 1); return;
    case BrowserJsElement: browser_js_make_string(value, "[object Element]", sizeof("[object Element]") - 1); return;
    case BrowserJsInteger: break;
    }
    char digits[12];
    unsigned first = sizeof(digits);
    unsigned number = value->number < 0 ? 0u - (unsigned)value->number : (unsigned)value->number;
    do
    {
        digits[--first] = (char)('0' + number % 10);
        number /= 10;
    } while (number);
    if (value->number < 0)
        digits[--first] = '-';
    browser_js_make_string(value, digits + first, sizeof(digits) - first);
}

static int browser_js_truthy(const BrowserJsValue *value)
{
    switch (value->type)
    {
    case BrowserJsBoolean: case BrowserJsInteger: return value->number != 0;
    case BrowserJsString: return value->length != 0;
    case BrowserJsDocument: case BrowserJsElement: return 1;
    default: return 0;
    }
}

static int browser_js_compare_strings(const BrowserJsValue *left, const BrowserJsValue *right)
{
    unsigned shorter = left->length < right->length ? left->length : right->length;
    for (unsigned index = 0; index < shorter; ++index)
        if (left->bytes[index] != right->bytes[index])
            return (int)left->bytes[index] - (int)right->bytes[index];
    return (int)left->length - (int)right->length;
}

static int browser_js_equals(const BrowserJsValue *left, const BrowserJsValue *right, int strict)
{
    if (left->type == right->type)
    {
        if (left->type == BrowserJsString)
            return !browser_js_compare_strings(left, right);
        return left->number == right->number;
    }
    if (strict)
        return 0;
    if (left->type <= BrowserJsNull || right->type <= BrowserJsNull)
        return left->type <= BrowserJsNull && right->type <= BrowserJsNull;
    int a, b;
    return browser_js_integer(left, &a) && browser_js_integer(right, &b) && a == b;
}

static int browser_js_binary(BrowserJsValue *left, BrowserJsValue *right, int operation)
{
    if (operation == BrowserJsStrictEqual || operation == BrowserJsStrictNotEqual ||
        operation == BrowserJsEqual || operation == BrowserJsNotEqual)
    {
        int equal = browser_js_equals(left, right, operation == BrowserJsStrictEqual || operation == BrowserJsStrictNotEqual);
        browser_js_scalar(left, BrowserJsBoolean, equal ^ (operation == BrowserJsNotEqual || operation == BrowserJsStrictNotEqual));
        return 1;
    }
    if (operation == '+' && (left->type == BrowserJsString || right->type == BrowserJsString))
    {
        browser_js_stringify(left);
        browser_js_stringify(right);
        if (right->length > sizeof(left->bytes) - left->length)
            return 0;
        browser_js_copy(left->bytes + left->length, right->bytes, right->length);
        left->length += right->length;
        return 1;
    }
    if (operation == '<' || operation == '>' || operation == BrowserJsLessEqual || operation == BrowserJsGreaterEqual)
    {
        int relation;
        if (left->type == BrowserJsString && right->type == BrowserJsString)
            relation = browser_js_compare_strings(left, right);
        else
        {
            int a, b;
            if (!browser_js_integer(left, &a) || !browser_js_integer(right, &b))
                return 0;
            relation = (a > b) - (a < b);
        }
        int result = operation == '<' ? relation < 0 : operation == '>' ? relation > 0 :
            operation == BrowserJsLessEqual ? relation <= 0 : relation >= 0;
        browser_js_scalar(left, BrowserJsBoolean, result);
        return 1;
    }
    int a, b;
    long long value;
    if (!browser_js_integer(left, &a) || !browser_js_integer(right, &b))
        return 0;
    switch (operation)
    {
    case '+': value = (long long)a + b; break;
    case '-': value = (long long)a - b; break;
    case '*': value = (long long)a * b; break;
    case '/': case '%':
        if (!b || (b == -1 && a == (-2147483647 - 1)))
            return 0;
        if (operation == '/' && a % b)
            return 0;
        value = operation == '/' ? a / b : a % b;
        break;
    default: return 0;
    }
    if (value < -2147483648ll || value > 2147483647ll)
        return 0;
    browser_js_scalar(left, BrowserJsInteger, (int)value);
    return 1;
}

static int browser_js_register_click(unsigned element, const unsigned char *source, unsigned length)
{
    if (!element || !source || length > BrowserJsCallbackBytes || browserJs.callbacks == BrowserJsCallbacks)
        return 0;
    BrowserJsCallback *callback = &browserJs.callback[browserJs.callbacks++];
    callback->element = element;
    callback->length = length;
    browser_js_copy(callback->source, source, length);
    return 1;
}

static int browser_js_has_click_handler(unsigned element)
{
    for (unsigned index = 0; index < browserJs.callbacks; ++index)
        if (browserJs.callback[index].element == element)
            return 1;
    return 0;
}

static int browser_js_expression(BrowserJsParser *parser, BrowserJsExpression *out, int minimum, int execute);

static int browser_js_callback(BrowserJsParser *parser, const unsigned char **source, unsigned *length)
{
    int function = browser_js_take_word(parser, "function");
    if (function && parser->token.kind == BrowserJsName)
        browser_js_next(parser);
    if (!browser_js_need(parser, '(') || !browser_js_need(parser, ')') ||
        (!function && !browser_js_need(parser, BrowserJsArrow)) || parser->token.kind != '{')
        return browser_js_fail(parser);
    *source = parser->token.text + 1;
    browser_js_next(parser);
    unsigned braces = 1;
    while (!parser->failed && parser->token.kind != BrowserJsEnd)
    {
        int kind = parser->token.kind;
        if (kind == '{')
            ++braces;
        if (kind == '}' && --braces == 0)
        {
            *length = (unsigned)(parser->token.text - *source);
            browser_js_next(parser);
            return 1;
        }
        browser_js_next(parser);
    }
    return browser_js_fail(parser);
}

static int browser_js_assign(BrowserJsExpression *target, BrowserJsValue *value)
{
    if (target->reference == BrowserJsVariableReference)
    {
        if (browserJs.variable[target->slot].constant)
            return 0;
        browserJs.variable[target->slot].value = *value;
        return 1;
    }
    if (target->reference == BrowserJsTextReference)
    {
        BrowserJsValue text = *value;
        if (text.type == BrowserJsNull || text.type == BrowserJsUndefined)
            browser_js_scalar(&text, BrowserJsString, 0);
        else
            browser_js_stringify(&text);
        return browser_js_dom_write(target->slot, text.bytes, text.length);
    }
    return 0;
}

static int browser_js_member(BrowserJsParser *parser, BrowserJsExpression *out, int execute)
{
    BrowserJsToken member = parser->token;
    if (!browser_js_need(parser, BrowserJsName))
        return 0;
    out->reference = BrowserJsNoReference;
    int byId = browser_js_word(member, "getElementById");
    if (byId || browser_js_word(member, "querySelector"))
    {
        BrowserJsExpression argument;
        if ((execute && out->value.type != BrowserJsDocument) || !browser_js_need(parser, '(') ||
            !browser_js_expression(parser, &argument, 1, execute) || !browser_js_need(parser, ')'))
            return browser_js_fail(parser);
        unsigned element = 0;
        if (execute)
        {
            browser_js_stringify(&argument.value);
            element = browser_js_dom_find(argument.value.bytes, argument.value.length, byId);
        }
        browser_js_scalar(&out->value, element ? BrowserJsElement : BrowserJsNull, (int)element);
        return 1;
    }
    if (browser_js_word(member, "textContent") || browser_js_word(member, "innerText"))
    {
        if (execute && out->value.type != BrowserJsElement)
            return browser_js_fail(parser);
        out->reference = BrowserJsTextReference;
        out->slot = (unsigned)out->value.number;
        browser_js_scalar(&out->value, BrowserJsString, 0);
        if (execute)
        {
            unsigned length = browser_js_dom_read(out->slot, out->value.bytes, sizeof(out->value.bytes));
            out->value.length = length < sizeof(out->value.bytes) ? length : sizeof(out->value.bytes);
        }
        return 1;
    }
    if (browser_js_word(member, "addEventListener"))
    {
        BrowserJsExpression event;
        const unsigned char *source;
        unsigned length;
        if ((execute && out->value.type != BrowserJsElement) || !browser_js_need(parser, '(') ||
            !browser_js_expression(parser, &event, 1, execute) || !browser_js_need(parser, ',') ||
            !browser_js_callback(parser, &source, &length) || !browser_js_need(parser, ')'))
            return browser_js_fail(parser);
        if (execute && (event.value.type != BrowserJsString || !browser_js_literal(event.value.bytes, event.value.length, "click") ||
                        !browser_js_register_click((unsigned)out->value.number, source, length)))
            return browser_js_fail(parser);
        browser_js_scalar(&out->value, BrowserJsUndefined, 0);
        return 1;
    }
    if (browser_js_word(member, "length"))
    {
        if (execute && out->value.type != BrowserJsString)
            return browser_js_fail(parser);
        unsigned units = 0;
        if (execute)
            for (unsigned index = 0; index < out->value.length; ++index)
            {
                unsigned char ch = out->value.bytes[index];
                if ((ch & 0xc0) != 0x80)
                    units += (ch >= 0xf0 && ch <= 0xf4) ? 2 : 1;
            }
        browser_js_scalar(&out->value, BrowserJsInteger, (int)units);
        return 1;
    }
    return browser_js_fail(parser);
}

static int browser_js_primary(BrowserJsParser *parser, BrowserJsExpression *out, int execute)
{
    BrowserJsToken token = parser->token;
    out->reference = BrowserJsNoReference;
    out->slot = 0;
    browser_js_scalar(&out->value, BrowserJsUndefined, 0);
    switch (token.kind)
    {
    case BrowserJsName:
    {
        browser_js_next(parser);
        if (browser_js_word(token, "true") || browser_js_word(token, "false"))
            browser_js_scalar(&out->value, BrowserJsBoolean, token.text[0] == 't');
        else if (browser_js_word(token, "null"))
            browser_js_scalar(&out->value, BrowserJsNull, 0);
        else if (browser_js_word(token, "document"))
            browser_js_scalar(&out->value, BrowserJsDocument, 0);
        else if (!browser_js_word(token, "undefined"))
        {
            int variable = execute ? browser_js_find_variable(token) : -1;
            if (execute && variable < 0)
                return browser_js_fail(parser);
            out->reference = BrowserJsVariableReference;
            if (execute)
            {
                out->slot = (unsigned)variable;
                out->value = browserJs.variable[variable].value;
            }
        }
        break;
    }
    case BrowserJsNumber:
    {
        int number;
        if (!browser_js_read_integer(token.text, token.length, &number))
            return browser_js_fail(parser);
        browser_js_scalar(&out->value, BrowserJsInteger, number);
        browser_js_next(parser);
        break;
    }
    case BrowserJsQuoted:
        if (!browser_js_quoted(token, &out->value))
            return browser_js_fail(parser);
        browser_js_next(parser);
        break;
    case '(':
        browser_js_next(parser);
        if (!browser_js_expression(parser, out, 1, execute) || !browser_js_need(parser, ')'))
            return 0;
        break;
    default: return browser_js_fail(parser);
    }
    while (browser_js_take(parser, '.'))
        if (!browser_js_member(parser, out, execute))
            return 0;
    if (!parser->token.newline && (parser->token.kind == BrowserJsIncrement || parser->token.kind == BrowserJsDecrement))
    {
        int delta = parser->token.kind == BrowserJsIncrement ? 1 : -1;
        browser_js_next(parser);
        if (!out->reference)
            return browser_js_fail(parser);
        if (execute)
        {
            int before;
            if (!browser_js_integer(&out->value, &before) || (delta > 0 && before == 2147483647) ||
                (delta < 0 && before == (-2147483647 - 1)))
                return browser_js_fail(parser);
            BrowserJsValue value;
            browser_js_scalar(&value, BrowserJsInteger, before + delta);
            if (!browser_js_assign(out, &value))
                return browser_js_fail(parser);
            browser_js_scalar(&out->value, BrowserJsInteger, before);
        }
        out->reference = BrowserJsNoReference;
    }
    return !parser->failed;
}

static int browser_js_precedence(int token)
{
    switch (token)
    {
    case '=': case BrowserJsAddAssign: case BrowserJsSubAssign: return 1;
    case '?': return 2;
    case BrowserJsOr: return 3;
    case BrowserJsAnd: return 4;
    case BrowserJsEqual: case BrowserJsNotEqual: case BrowserJsStrictEqual: case BrowserJsStrictNotEqual: return 5;
    case '<': case '>': case BrowserJsLessEqual: case BrowserJsGreaterEqual: return 6;
    case '+': case '-': return 7;
    case '*': case '/': case '%': return 8;
    default: return 0;
    }
}

static int browser_js_expression_impl(BrowserJsParser *parser, BrowserJsExpression *out, int minimum, int execute)
{
    int prefix = parser->token.kind;
    if (prefix == '!' || prefix == '+' || prefix == '-')
    {
        browser_js_next(parser);
        if (!browser_js_expression(parser, out, 9, execute))
            return 0;
        if (execute && prefix == '!')
            browser_js_scalar(&out->value, BrowserJsBoolean, !browser_js_truthy(&out->value));
        else if (execute)
        {
            int number;
            if (!browser_js_integer(&out->value, &number) || (prefix == '-' && number == (-2147483647 - 1)))
                return browser_js_fail(parser);
            browser_js_scalar(&out->value, BrowserJsInteger, prefix == '-' ? -number : number);
        }
        out->reference = BrowserJsNoReference;
    }
    else if (!browser_js_primary(parser, out, execute))
        return 0;

    for (int level = browser_js_precedence(parser->token.kind); level >= minimum;
         level = browser_js_precedence(parser->token.kind))
    {
        int operation = parser->token.kind;
        browser_js_next(parser);
        int rightExecution = execute;
        if (operation == BrowserJsAnd)
            rightExecution = execute && browser_js_truthy(&out->value);
        if (operation == BrowserJsOr)
            rightExecution = execute && !browser_js_truthy(&out->value);
        BrowserJsExpression right;
        if (operation == '?')
        {
            int yes = execute && browser_js_truthy(&out->value);
            if (!browser_js_expression(parser, &right, 1, yes) || !browser_js_need(parser, ':'))
                return 0;
            if (yes)
                out->value = right.value;
            if (!browser_js_expression(parser, &right, 1, execute && !yes))
                return 0;
            if (execute && !yes)
                out->value = right.value;
        }
        else
        {
            if (!browser_js_expression(parser, &right, level == 1 ? level : level + 1, rightExecution))
                return 0;
            if (level == 1)
            {
                if (!out->reference)
                    return browser_js_fail(parser);
                if (execute)
                {
                    if (operation == '=')
                        out->value = right.value;
                    else if (!browser_js_binary(&out->value, &right.value, operation == BrowserJsAddAssign ? '+' : '-'))
                        return browser_js_fail(parser);
                    if (!browser_js_assign(out, &out->value))
                        return browser_js_fail(parser);
                }
            }
            else if (operation == BrowserJsAnd || operation == BrowserJsOr)
            {
                if (rightExecution)
                    out->value = right.value;
            }
            else if (execute && !browser_js_binary(&out->value, &right.value, operation))
                return browser_js_fail(parser);
        }
        out->reference = BrowserJsNoReference;
    }
    return !parser->failed;
}

static int browser_js_expression(BrowserJsParser *parser, BrowserJsExpression *out, int minimum, int execute)
{
    if (!browser_js_enter(parser))
        return 0;
    int result = browser_js_expression_impl(parser, out, minimum, execute);
    --parser->depth;
    return result;
}

static int browser_js_statement_end(BrowserJsParser *parser)
{
    return browser_js_take(parser, ';') || parser->token.kind == BrowserJsEnd || parser->token.kind == '}' ||
        parser->token.newline || browser_js_fail(parser);
}

static int browser_js_declaration(BrowserJsParser *parser, int constant, int isVar, int execute)
{
    do
    {
        BrowserJsToken name = parser->token;
        if (!browser_js_need(parser, BrowserJsName) || name.length > BrowserJsNameBytes)
            return browser_js_fail(parser);
        BrowserJsExpression initial;
        browser_js_scalar(&initial.value, BrowserJsUndefined, 0);
        int initialized = browser_js_take(parser, '=');
        if (initialized ? !browser_js_expression(parser, &initial, 1, execute) : constant)
            return browser_js_fail(parser);
        if (execute)
        {
            int existing = browser_js_find_variable(name);
            BrowserJsVariable *variable;
            if (existing >= 0 && (unsigned)existing >= parser->scope)
            {
                variable = &browserJs.variable[existing];
                if (!isVar || !variable->isVar)
                    return browser_js_fail(parser);
                if (!initialized)
                    continue;
            }
            else
            {
                if (browserJs.variables == BrowserJsVariables)
                    return browser_js_fail(parser);
                variable = &browserJs.variable[browserJs.variables++];
                variable->length = name.length;
                variable->constant = constant;
                variable->isVar = isVar;
                browser_js_copy(variable->name, name.text, name.length);
            }
            variable->value = initial.value;
        }
    } while (browser_js_take(parser, ','));
    return browser_js_statement_end(parser);
}

static int browser_js_statement(BrowserJsParser *parser, int execute);

static int browser_js_statement_impl(BrowserJsParser *parser, int execute)
{
    if (browser_js_take(parser, ';'))
        return 1;
    if (browser_js_take(parser, '{'))
    {
        unsigned previousScope = parser->scope;
        unsigned variables = browserJs.variables;
        parser->scope = variables;
        while (parser->token.kind != '}' && parser->token.kind != BrowserJsEnd && !parser->failed)
            if (!browser_js_statement(parser, execute && !parser->returned))
                break;
        browserJs.variables = variables;
        parser->scope = previousScope;
        return browser_js_need(parser, '}');
    }
    if (browser_js_take_word(parser, "if"))
    {
        BrowserJsExpression condition;
        if (!browser_js_need(parser, '(') || !browser_js_expression(parser, &condition, 1, execute) ||
            !browser_js_need(parser, ')'))
            return 0;
        int yes = execute && browser_js_truthy(&condition.value);
        if (!browser_js_statement(parser, yes))
            return 0;
        return !browser_js_take_word(parser, "else") || browser_js_statement(parser, execute && !yes);
    }
    if (browser_js_take_word(parser, "const"))
        return browser_js_declaration(parser, 1, 0, execute);
    if (browser_js_take_word(parser, "let"))
        return browser_js_declaration(parser, 0, 0, execute);
    if (browser_js_take_word(parser, "var"))
        return browser_js_declaration(parser, 0, 1, execute);
    if (browser_js_take_word(parser, "return"))
    {
        if (!parser->event)
            return browser_js_fail(parser);
        BrowserJsExpression result;
        if (!parser->token.newline && parser->token.kind != ';' && parser->token.kind != '}' &&
            parser->token.kind != BrowserJsEnd && !browser_js_expression(parser, &result, 1, execute))
            return 0;
        if (execute)
            parser->returned = 1;
        return browser_js_statement_end(parser);
    }
    BrowserJsExpression result;
    return browser_js_expression(parser, &result, 1, execute) && browser_js_statement_end(parser);
}

static int browser_js_statement(BrowserJsParser *parser, int execute)
{
    if (!browser_js_enter(parser))
        return 0;
    int result = browser_js_statement_impl(parser, execute);
    --parser->depth;
    return result;
}

static int browser_js_execute(const unsigned char *source, unsigned length, int event)
{
    if (!source || length > BrowserJsScriptBytes)
        return 0;
    unsigned budget = event || browserJs.budget >= BrowserJsScriptTokens ? BrowserJsScriptTokens : browserJs.budget;
    unsigned variables = browserJs.variables;
    BrowserJsParser parser = {.next = source, .end = source + length, .tokens = budget,
        .scope = event ? variables : 0, .event = event};
    browser_js_next(&parser);
    while (parser.token.kind != BrowserJsEnd && !parser.failed)
        if (!browser_js_statement(&parser, !parser.returned))
            break;
    if (event)
        browserJs.variables = variables;
    else
        browserJs.budget -= budget - parser.tokens;
    return !parser.failed && parser.token.kind == BrowserJsEnd;
}

static void browser_js_reset(void)
{
    browserJs.variables = 0;
    browserJs.callbacks = 0;
    browserJs.budget = BrowserJsPageTokens;
}

static int browser_js_run(const unsigned char *source, unsigned length)
{
    return browser_js_execute(source, length, 0);
}

static int browser_js_click(unsigned element)
{
    int ran = 0;
    unsigned callbacks = browserJs.callbacks;
    for (unsigned index = 0; index < callbacks; ++index)
    {
        const BrowserJsCallback *callback = &browserJs.callback[index];
        if (callback->element == element)
        {
            browser_js_execute(callback->source, callback->length, 1);
            ran = 1;
        }
    }
    return ran;
}
