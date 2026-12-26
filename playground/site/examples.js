export const examples = [
    {
        name: 'Arctic temperatures',
        code: [
            '° Celsius to Fahrenheit °',
            'func fahrenheit(c: number): number {',
            '    return c * 9 / 5 + 32;',
            '}',
            '',
            'local data = [-28, -12, -5, 0, 4];',
            '',
            'print("Arctic station • North\\n\\n");',
            'for (c : data) {',
            '    local f = fahrenheit(c);',
            '    print($"{c} °C  →  {f} °F\\n");',
            '}'
        ]
    },
    {
        name: 'Hello, world',
        code: ['print("Hello, ArcticC!\\n");']
    },
    {
        name: 'Standard input',
        input: 'Tromsø',
        code: [
            'import "std:io" as io;',
            '',
            '° Change the city in the Input tab °',
            'local city = io.readLine();',
            'io.writeLine($"Welcome to {city}!");'
        ]
    },
    {
        name: 'Slovenščina',
        code: [
            '#jezik sl',
            'uvozi "std:math" kot math;',
            '',
            'lokalno meritve = [12, -8, 4, -17];',
            'lokalno najnižja = meritve[0];',
            'za (t : meritve) {',
            '    najnižja = math.min(najnižja, t);',
            '}',
            'izpiši($"Najnižja temperatura je {najnižja} °C.\\n");'
        ]
    },
    {
        name: 'Read JSON',
        code: [
            'import "std:json" as json;',
            '',
            'local data = json.tryParse("[2, 4, 7]");',
            'if (data.ok) {',
            '    local sum = 0;',
            '    for (item : data.value) {',
            '        sum = sum + item;',
            '    }',
            '    print($"Total: {sum}");',
            '} else {',
            '    print(data.error);',
            '}'
        ]
    },
    {
        name: 'Typed records',
        code: [
            'type Reading {',
            '    value: number;',
            '    unit: string;',
            '}',
            '',
            'func adjust(r: Reading, offset: number = 0): Reading {',
            '    return Reading(r.value + offset, r.unit);',
            '}',
            '',
            'local measured = Reading(20, "°C");',
            'local corrected = adjust(offset: 2, r: measured);',
            'assert(corrected.value == 22);',
            'print($"{corrected.value} {corrected.unit}");'
        ]
    },
    {
        id: 'temperature-change',
        name: 'Temperature change',
        code: [
            'local morning = -4;',
            'local afternoon = 3;',
            'print(afternoon - morning);'
        ]
    }
];
