// The playground and the CLI tests use the same examples and exact outputs.
// Each case starts a fresh program. Neither print nor izpiši adds a newline.
import {trail, robot, network} from './academy-exercises.js';

const weather = [
    {
        id: 'signal',
        en: {
            title: 'Send a signal',
            intro: 'A weather station sends a short message when it starts. In ArcticC, print writes the text between the quotes.',
            task: 'Change the message to OK in capital letters.',
            hint: 'Replace the question mark. Keep the quotes and the semicolon at the end.',
            starter: 'print("?");',
            solution: 'print("OK");'
        },
        sl: {
            title: 'Pošlji signal',
            intro: 'Vremenska postaja ob vklopu pošlje kratko sporočilo. Prva vrstica vključi slovenske ključne besede. Ukaz izpiši prikaže besedilo med narekovaji.',
            task: 'Sporočilo spremeni v OK z velikima črkama.',
            hint: 'Zamenjaj vprašaj. Ohrani narekovaje in podpičje na koncu.',
            starter: '#jezik sl\nizpiši("?");',
            solution: '#jezik sl\nizpiši("OK");'
        },
        cases: [{ input: '', output: 'OK' }]
    },
    {
        id: 'station',
        en: {
            title: 'Label a station',
            intro: 'readLine() reads one line of input. The variable name holds the text. In a string starting with $, braces insert a value.',
            task: 'Put the station name in square brackets. For example, Bled becomes [Bled].',
            hint: 'Inside the quotes, keep {name} and place a bracket on each side.',
            starter: `local name = readLine();
print($"{name}");`,
            solution: `local name = readLine();
print($"[{name}]");`
        },
        sl: {
            title: 'Označi postajo',
            intro: 'Funkcija preberi() prebere eno vrstico vhoda. Spremenljivka ime shrani besedilo. V nizu, ki se začne z $, zaviti oklepaji vstavijo vrednost.',
            task: 'Ime postaje izpiši v oglatih oklepajih. Tako iz Bled dobiš [Bled].',
            hint: 'Med narekovajema ohrani {ime} in ga obdaj z oglatima oklepajema.',
            starter: `#jezik sl
lokalno ime = preberi();
izpiši($"{ime}");`,
            solution: `#jezik sl
lokalno ime = preberi();
izpiši($"[{ime}]");`
        },
        cases: [
            { input: 'Bled', output: '[Bled]' },
            { input: 'Črni Vrh', output: '[Črni Vrh]' },
            { input: 'Tromsø', output: '[Tromsø]' }
        ]
    },
    {
        id: 'samples',
        en: {
            title: 'Plan the readings',
            intro: 'Input arrives as text. Import the string library as str and use str.parseNumber to turn a line of digits into a number.',
            task: 'The station takes four readings per hour. Read the number of hours and print the total number of readings.',
            hint: 'Use * to multiply hours by the number of readings in one hour.',
            starter: `import "std:string" as str;

local hours = str.parseNumber(readLine());
local readings = hours;
print(readings);`,
            solution: `import "std:string" as str;

local hours = str.parseNumber(readLine());
local readings = hours * 4;
print(readings);`
        },
        sl: {
            title: 'Načrtuj meritve',
            intro: 'Vhod je besedilo. Knjižnico za nize uvozimo pod imenom niz. Funkcija niz.parseNumber pretvori zapis iz števk v število.',
            task: 'Postaja opravi štiri meritve na uro. Preberi število ur in izpiši skupno število meritev.',
            hint: 'Z znakom * pomnoži število ur s številom meritev v eni uri.',
            starter: `#jezik sl
uvozi "std:string" kot niz;

lokalno ure = niz.parseNumber(preberi());
lokalno meritve = ure;
izpiši(meritve);`,
            solution: `#jezik sl
uvozi "std:string" kot niz;

lokalno ure = niz.parseNumber(preberi());
lokalno meritve = ure * 4;
izpiši(meritve);`
        },
        cases: [
            { input: '6', output: '24' },
            { input: '1', output: '4' },
            { input: '24', output: '96' }
        ]
    },
    {
        id: 'frost',
        en: {
            title: 'Set a frost alert',
            intro: 'An if statement chooses which block to run. At exactly 0 °C this station keeps the alert off.',
            task: 'Print FROST for temperatures below zero and OK for all other temperatures.',
            hint: 'Try zero as input. Use < for a strict comparison.',
            starter: `import "std:string" as str;
local t = str.parseNumber(readLine());

if (t <= 0) {
    print("FROST");
} else {
    print("OK");
}`,
            solution: `import "std:string" as str;
local t = str.parseNumber(readLine());

if (t < 0) {
    print("FROST");
} else {
    print("OK");
}`
        },
        sl: {
            title: 'Nastavi opozorilo za mraz',
            intro: 'Stavek če določi, kateri del programa se izvede. Pri natanko 0 °C naj opozorilo ostane izklopljeno.',
            task: 'Pri temperaturi pod ničlo izpiši FROST, pri vseh drugih temperaturah pa OK.',
            hint: 'Za vhod poskusi ničlo. Za strogo primerjavo uporabi znak <.',
            starter: `#jezik sl
uvozi "std:string" kot niz;
lokalno t = niz.parseNumber(preberi());

če (t <= 0) {
    izpiši("FROST");
} sicer {
    izpiši("OK");
}`,
            solution: `#jezik sl
uvozi "std:string" kot niz;
lokalno t = niz.parseNumber(preberi());

če (t < 0) {
    izpiši("FROST");
} sicer {
    izpiši("OK");
}`
        },
        cases: [
            { input: '0', output: 'OK' },
            { input: '-0.5', output: 'FROST' },
            { input: '8', output: 'OK' }
        ]
    },
    {
        id: 'minutes',
        en: {
            title: 'Measure downtime',
            intro: 'A function takes inputs and returns a value to the caller. Here the first line gives hours offline and the second gives extra minutes.',
            task: 'Complete the function so it returns the entire outage in minutes. Two hours and five minutes should give 125.',
            hint: 'Convert h to minutes before adding m. Put the expression after return.',
            starter: `import "std:string" as str;

func minutes(h, m) {
    return m;
}

local hours = str.parseNumber(readLine());
local extra = str.parseNumber(readLine());
print(minutes(hours, extra));`,
            solution: `import "std:string" as str;

func minutes(h, m) {
    return h * 60 + m;
}

local hours = str.parseNumber(readLine());
local extra = str.parseNumber(readLine());
print(minutes(hours, extra));`
        },
        sl: {
            title: 'Izmeri trajanje izpada',
            intro: 'Funkcija prejme podatke in vrne rezultat. V prvi vrstici vhoda je število celih ur izpada, v drugi pa število dodatnih minut.',
            task: 'Dopolni funkcijo, da vrne celotno trajanje izpada v minutah. Za dve uri in pet minut naj vrne 125.',
            hint: 'Najprej pretvori h v minute, nato prištej m. Izraz napiši za besedo vrni.',
            starter: `#jezik sl
uvozi "std:string" kot niz;

func minute(h, m) {
    vrni m;
}

lokalno ure = niz.parseNumber(preberi());
lokalno dodatne = niz.parseNumber(preberi());
izpiši(minute(ure, dodatne));`,
            solution: `#jezik sl
uvozi "std:string" kot niz;

func minute(h, m) {
    vrni h * 60 + m;
}

lokalno ure = niz.parseNumber(preberi());
lokalno dodatne = niz.parseNumber(preberi());
izpiši(minute(ure, dodatne));`
        },
        cases: [
            { input: '2\n5', output: '125' },
            { input: '0\n45', output: '45' },
            { input: '24\n0', output: '1440' }
        ]
    },
    {
        id: 'snow',
        en: {
            title: 'Add up snowfall',
            intro: 'json.parse reads a JSON array such as [1,2,3]. A for loop visits its items one at a time. Each number is one day’s fresh snow in centimetres.',
            task: 'Print the total snowfall for all days. An empty array should give 0.',
            hint: 'The loop currently overwrites total. Add cm to the previous total on each pass.',
            starter: `import "std:json" as json;

local days = json.parse(readLine());
local total = 0;
for (cm : days) {
    total = cm;
}
print(total);`,
            solution: `import "std:json" as json;

local days = json.parse(readLine());
local total = 0;
for (cm : days) {
    total = total + cm;
}
print(total);`
        },
        sl: {
            title: 'Seštej novozapadli sneg',
            intro: 'Funkcija json.parse prebere polje v zapisu JSON, na primer [1,2,3]. Zanka za obišče vsak element posebej. Vsako število predstavlja dnevno količino novega snega v centimetrih.',
            task: 'Izpiši skupno količino novega snega za vse dni. Za prazno polje izpiši 0.',
            hint: 'Zanka zdaj prepiše vsoto. Ob vsakem koraku prištej cm k prejšnji vsoti.',
            starter: `#jezik sl
uvozi "std:json" kot json;

lokalno dnevi = json.parse(preberi());
lokalno vsota = 0;
za (cm : dnevi) {
    vsota = cm;
}
izpiši(vsota);`,
            solution: `#jezik sl
uvozi "std:json" kot json;

lokalno dnevi = json.parse(preberi());
lokalno vsota = 0;
za (cm : dnevi) {
    vsota = vsota + cm;
}
izpiši(vsota);`
        },
        cases: [
            { input: '[4,0,9,2]', output: '15' },
            { input: '[8,3]', output: '11' },
            { input: '[]', output: '0' }
        ]
    },
    {
        id: 'minimum',
        en: {
            title: 'Find the coldest reading',
            intro: 'The first item in an array has index 0. Use it as your starting point. The math library provides min(a, b), which returns the smaller value.',
            task: 'Find and print the lowest temperature in a nonempty array. Check that it works when all readings are positive.',
            hint: 'Start with values[0]. In the loop, compare the current low with t using math.min.',
            starter: `import "std:json" as json;
import "std:math" as math;

local values = json.parse(readLine());
local low = 0;
for (t : values) {
    low = t;
}
print(low);`,
            solution: `import "std:json" as json;
import "std:math" as math;

local values = json.parse(readLine());
local low = values[0];
for (t : values) {
    low = math.min(low, t);
}
print(low);`
        },
        sl: {
            title: 'Poišči najnižjo temperaturo',
            intro: 'Prvi element polja ima indeks 0. Uporabi ga kot začetno vrednost. Funkcija min(a, b) iz matematične knjižnice vrne manjšo od dveh vrednosti.',
            task: 'Poišči in izpiši najnižjo temperaturo v nepraznem polju. Preveri še primer, ko so vse temperature pozitivne.',
            hint: 'Začni z meritve[0]. V zanki s funkcijo math.min primerjaj doslej najnižjo temperaturo s trenutno vrednostjo t.',
            starter: `#jezik sl
uvozi "std:json" kot json;
uvozi "std:math" kot math;

lokalno meritve = json.parse(preberi());
lokalno najnižja = 0;
za (t : meritve) {
    najnižja = t;
}
izpiši(najnižja);`,
            solution: `#jezik sl
uvozi "std:json" kot json;
uvozi "std:math" kot math;

lokalno meritve = json.parse(preberi());
lokalno najnižja = meritve[0];
za (t : meritve) {
    najnižja = math.min(najnižja, t);
}
izpiši(najnižja);`
        },
        cases: [
            { input: '[3,-8,2,-1]', output: '-8' },
            { input: '[4,9,5]', output: '4' },
            { input: '[6]', output: '6' }
        ]
    },
    {
        id: 'report',
        en: {
            title: 'Build a frost report',
            intro: 'Combine a function, a loop and a condition to summarise a day of readings. len gives the number of items in the array.',
            task: 'Print the count below zero, a slash and the total count. For [-2,0,4,-1] print 2/4. For [] print 0/0.',
            hint: 'Increase count only when t < 0. After the call, insert both numbers in a single string starting with $.',
            starter: `import "std:json" as json;

func frost(values) {
    local count = 0;
    for (t : values) {
        ° Check this reading. °
    }
    return count;
}

local data = json.parse(readLine());
local cold = frost(data);
print(cold);`,
            solution: `import "std:json" as json;

func frost(values) {
    local count = 0;
    for (t : values) {
        if (t < 0) {
            count = count + 1;
        }
    }
    return count;
}

local data = json.parse(readLine());
local cold = frost(data);
print($"{cold}/{len(data)}");`
        },
        sl: {
            title: 'Pripravi dnevno poročilo',
            intro: 'S funkcijo, zanko in pogojem povzemimo dnevne meritve. Funkcija len vrne število elementov polja.',
            task: 'Izpiši število meritev pod ničlo, poševnico in število vseh meritev. Za [-2,0,4,-1] izpiši 2/4. Za [] izpiši 0/0.',
            hint: 'Števec povečaj samo, kadar je t < 0. Po klicu funkcije vstavi obe števili v en niz, ki se začne z znakom $.',
            starter: `#jezik sl
uvozi "std:json" kot json;

func mraz(meritve) {
    lokalno števec = 0;
    za (t : meritve) {
        ° Preveri to meritev. °
    }
    vrni števec;
}

lokalno podatki = json.parse(preberi());
lokalno hladne = mraz(podatki);
izpiši(hladne);`,
            solution: `#jezik sl
uvozi "std:json" kot json;

func mraz(meritve) {
    lokalno števec = 0;
    za (t : meritve) {
        če (t < 0) {
            števec = števec + 1;
        }
    }
    vrni števec;
}

lokalno podatki = json.parse(preberi());
lokalno hladne = mraz(podatki);
izpiši($"{hladne}/{len(podatki)}");`
        },
        cases: [
            { input: '[-2,0,4,-1]', output: '2/4' },
            { input: '[0,8,2]', output: '0/3' },
            { input: '[-5,-2,-1]', output: '3/3' },
            { input: '[]', output: '0/0' }
        ]
    }
];

export const modules = [
    {id: 'weather', en: 'Weather station', sl: 'Vremenska postaja', lessons: weather},
    {id: 'trail', en: 'Trail planner', sl: 'Načrt poti', lessons: trail},
    {id: 'robot', en: 'Rover', sl: 'Raziskovalni robot', lessons: robot},
    {id: 'network', en: 'Sensor network', sl: 'Mreža senzorjev', lessons: network}
];
export const lessons = modules.flatMap(group => group.lessons);
export const progressKey = (lang, item) => 'arcticc.course.1.' + lang + '.' + item.id;
