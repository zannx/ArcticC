// Each fix replaces one region of a runnable starter. The checker only compares
// output, so a learner can use any implementation that handles all the inputs.
function exercise(id, examples, en, sl) {
    function lesson({starter, fix: [before, after], ...text}, prefix = '') {
        const solution = starter.replace(before, () => after);
        return {...text, starter: prefix + starter, solution: prefix + solution};
    }
    return {
        id,
        cases: examples.map(([input, output]) => ({input, output})),
        en: lesson(en),
        sl: lesson(sl, '#jezik sl\n')
    };
}

export const trail = [
    exercise('trail-name', [
        ['  Triglav ', '[Triglav]'], ['Črni Vrh', '[Črni Vrh]'], [' Kranjska Gora  ', '[Kranjska Gora]']
    ], {
        title: 'Clean up a trail name',
        intro: 'People sometimes paste spaces around a place name. str.trim removes the spaces at either end.',
        task: 'Print the trimmed name in brackets. Keep spaces inside names such as Kranjska Gora.',
        hint: 'Pass the result of readLine() to str.trim before storing it.',
        starter: `import "std:string" as str;
local name = readLine();
print($"[{name}]");`,
        fix: ['readLine()', 'str.trim(readLine())']
    }, {
        title: 'Uredi ime poti',
        intro: 'Pri kopiranju imena kraja se včasih prikradejo presledki. Funkcija niz.trim jih odstrani na obeh koncih.',
        task: 'Izpiši očiščeno ime v oglatih oklepajih. Ohrani presledke znotraj imena, denimo v imenu Kranjska Gora.',
        hint: 'Rezultat klica preberi() podaj funkciji niz.trim, preden ga shraniš.',
        starter: `uvozi "std:string" kot niz;
lokalno ime = preberi();
izpiši($"[{ime}]");`,
        fix: ['preberi()', 'niz.trim(preberi())']
    }),
    exercise('trail-ends', [
        ['Bled,Vintgar,Radovna', 'Bled -> Radovna'], ['Koper,Izola', 'Koper -> Izola'], ['Ptuj', 'Ptuj -> Ptuj']
    ], {
        title: 'Find the endpoints',
        intro: 'str.split turns a line of comma-separated stops into an array. The first stop has index 0.',
        task: 'Print the first and last stops with an arrow between them. The input has at least one stop.',
        hint: 'The last index is one less than len(stops). Try a trail with just one stop.',
        starter: `import "std:string" as str;
local stops = str.split(readLine(), ",");
local last = 0;
print($"{stops[0]} -> {stops[last]}");`,
        fix: ['last = 0', 'last = len(stops) - 1']
    }, {
        title: 'Poišči začetek in cilj',
        intro: 'Funkcija niz.split iz vrstice postankov, ločenih z vejico, ustvari polje. Prvi postanek ima indeks 0.',
        task: 'Izpiši prvi in zadnji postanek s puščico med njima. Vhod ima vsaj en postanek.',
        hint: 'Zadnji indeks je za ena manjši od len(postanki). Poskusi pot z enim samim postankom.',
        starter: `uvozi "std:string" kot niz;
lokalno postanki = niz.split(preberi(), ",");
lokalno zadnji = 0;
izpiši($"{postanki[0]} -> {postanki[zadnji]}");`,
        fix: ['zadnji = 0', 'zadnji = len(postanki) - 1']
    }),
    exercise('duration', [
        ['137', '2h 17m'], ['60', '1h 0m'], ['45', '0h 45m'], ['0', '0h 0m']
    ], {
        title: 'Format a hiking time',
        intro: 'Each full hour uses 60 minutes. floor rounds down and % gives the remainder of a division.',
        task: 'Convert a nonnegative whole number of minutes to hours and remaining minutes. For 137 print 2h 17m.',
        hint: 'Divide by 60 inside floor. Use % with the same divisor for the leftover minutes.',
        starter: `import "std:string" as str;
local time = str.parseNumber(readLine());
local h = 0;
local m = time;
print($"{h}h {m}m");`,
        fix: ['h = 0;\nlocal m = time;', 'h = floor(time / 60);\nlocal m = time % 60;']
    }, {
        title: 'Prikaži čas hoje',
        intro: 'Vsako polno uro sestavlja 60 minut. Funkcija floor zaokroži navzdol, znak % pa vrne ostanek pri deljenju.',
        task: 'Celo nenegativno število minut pretvori v ure in preostale minute. Za 137 izpiši 2h 17m.',
        hint: 'Znotraj klica floor deli s 60. Za preostale minute uporabi % z istim deliteljem.',
        starter: `uvozi "std:string" kot niz;
lokalno čas = niz.parseNumber(preberi());
lokalno h = 0;
lokalno m = čas;
izpiši($"{h}h {m}m");`,
        fix: ['h = 0;\nlokalno m = čas;', 'h = floor(čas / 60);\nlokalno m = čas % 60;']
    }),
    exercise('pace', [
        ['[12,14,10]', '12'], ['[9,10]', '9.5'], ['[7]', '7'], ['[]', '-']
    ], {
        title: 'Compare split times',
        intro: 'The list holds one time in minutes for each kilometre. Return early from a function when there is no data.',
        task: 'Print the mean time per kilometre. For an empty list print a dash.',
        hint: 'Return "-" before dividing if len(times) is zero. Otherwise divide the sum by the count.',
        starter: `import "std:json" as json;

func mean(times) {
    local sum = 0;
    for (t : times) { sum = sum + t; }
    return sum;
}

print(mean(json.parse(readLine())));`,
        fix: ['return sum;', 'if (len(times) == 0) { return "-"; }\n    return sum / len(times);']
    }, {
        title: 'Primerjaj čase po kilometrih',
        intro: 'Za vsak kilometer imamo v seznamu čas hoje v minutah. Ko podatkov ni, lahko funkcijo zapustimo predčasno.',
        task: 'Izpiši povprečni čas na kilometer. Če je seznam prazen, izpiši vezaj.',
        hint: 'Če je len(časi) enak nič, pred deljenjem vrni "-". Sicer deli vsoto s številom časov.',
        starter: `uvozi "std:json" kot json;

func povprečje(časi) {
    lokalno vsota = 0;
    za (t : časi) { vsota = vsota + t; }
    vrni vsota;
}

izpiši(povprečje(json.parse(preberi())));`,
        fix: ['vrni vsota;', 'če (len(časi) == 0) { vrni "-"; }\n    vrni vsota / len(časi);']
    }),
    exercise('ascent', [
        ['[500,540,520,600]', '120'], ['[100,80,40]', '0'], ['[40,40,41]', '1'], ['[30]', '0']
    ], {
        title: 'Add up the climbs',
        intro: 'A trail can descend between climbs. The previous elevation lets you measure each change separately.',
        task: 'Given at least one elevation in metres, print the sum of all uphill changes. Ignore descents.',
        hint: 'Add a difference only when the current elevation is higher. Always update the previous elevation.',
        starter: `import "std:json" as json;
local heights = json.parse(readLine());
local previous = heights[0];
local gain = 0;
for (h : heights) {
    gain = gain + h - previous;
    previous = h;
}
print(gain);`,
        fix: ['gain = gain + h - previous;', 'if (h > previous) { gain = gain + h - previous; }']
    }, {
        title: 'Seštej vzpone',
        intro: 'Pot se med vzponi lahko spušča. S prejšnjo nadmorsko višino lahko izračunaš vsako spremembo posebej.',
        task: 'Za seznam z vsaj eno višino v metrih izpiši vsoto vseh vzponov. Spuste prezri.',
        hint: 'Razliko prištej le, kadar je trenutna višina večja od prejšnje. Prejšnjo višino vedno posodobi.',
        starter: `uvozi "std:json" kot json;
lokalno višine = json.parse(preberi());
lokalno prej = višine[0];
lokalno vzpon = 0;
za (h : višine) {
    vzpon = vzpon + h - prej;
    prej = h;
}
izpiši(vzpon);`,
        fix: ['vzpon = vzpon + h - prej;', 'če (h > prej) { vzpon = vzpon + h - prej; }']
    }),
    exercise('daylight', [
        ['[12,10,8]\n22', '2'], ['[30,2,1]\n10', '0'], ['[4,6,2]\n12', '3'], ['[]\n60', '0']
    ], {
        title: 'Stop before dark',
        intro: 'The first line lists the walking time for each section. The second gives the minutes of daylight left.',
        task: 'Count how many complete sections fit in order. Stop at the first one that takes too long.',
        hint: 'Use break before subtracting a time that exceeds the remaining budget. An exact fit is allowed.',
        starter: `import "std:json" as json;
local times = json.parse(readLine());
local left = json.parse(readLine());
local count = 0;
for (t : times) {
    left = left - t;
    count = count + 1;
}
print(count);`,
        fix: ['left = left - t;', 'if (t > left) { break; }\n    left = left - t;']
    }, {
        title: 'Ustavi se pred temo',
        intro: 'Prva vrstica vsebuje čase hoje po odsekih. Druga pove, koliko minut je še do mraka.',
        task: 'Preštej, koliko zaporednih odsekov lahko v celoti prehodiš. Ustavi se pri prvem predolgem odseku.',
        hint: 'Uporabi prekini, preden bi odštel več minut, kot jih še imaš. Pri enakem času lahko odsek prehodiš.',
        starter: `uvozi "std:json" kot json;
lokalno časi = json.parse(preberi());
lokalno ostane = json.parse(preberi());
lokalno število = 0;
za (t : časi) {
    ostane = ostane - t;
    število = število + 1;
}
izpiši(število);`,
        fix: ['ostane = ostane - t;', 'če (t > ostane) { prekini; }\n    ostane = ostane - t;']
    }),
    exercise('rest-stops', [
        ['[20,45,75,30]', '[45,75]'], ['[10,44]', '[]'], ['[60,60]', '[60,60]'], ['[]', '[]']
    ], {
        title: 'Schedule breaks',
        intro: 'list() creates a growable list. push appends an item, and json.stringify turns the result into text.',
        task: 'Collect the times of all sections lasting at least 45 minutes. Keep their order and print a JSON list.',
        hint: 'Put the push call inside an if block. Keep repeated times.',
        starter: `import "std:json" as json;
local long = list();
for (t : json.parse(readLine())) {
    push(long, t);
}
print(json.stringify(long));`,
        fix: ['push(long, t);', 'if (t >= 45) { push(long, t); }']
    }, {
        title: 'Načrtuj odmore',
        intro: 'Funkcija list() ustvari seznam, ki mu lahko s push dodajaš elemente. Funkcija json.stringify pretvori rezultat v besedilo.',
        task: 'Zberi čase vseh odsekov, ki trajajo vsaj 45 minut. Ohrani vrstni red in izpiši seznam v zapisu JSON.',
        hint: 'Klic push postavi v blok če. Ohrani tudi ponovljene čase.',
        starter: `uvozi "std:json" kot json;
lokalno dolgi = list();
za (t : json.parse(preberi())) {
    push(dolgi, t);
}
izpiši(json.stringify(dolgi));`,
        fix: ['push(dolgi, t);', 'če (t >= 45) { push(dolgi, t); }']
    }),
    exercise('itinerary', [
        ['Bled,Radovna,Vrata\n[50,65]', 'Bled -> Vrata (115 min)'],
        ['Ptuj\n[]', 'Ptuj -> Ptuj (0 min)'], ['A,B,C\n[25]', 'ERROR'], ['A,B\n[10,20]', 'ERROR']
    ], {
        title: 'Check the itinerary',
        intro: 'A route with three stops needs two walking times. The stops and the JSON list of times arrive on separate lines.',
        task: 'Print ERROR when the number of times is wrong. Otherwise print the route with its total time, as in Bled -> Vrata (115 min).',
        hint: 'Compare len(times) with len(stops) - 1. Add each time in a loop and use the last valid index for the destination.',
        starter: `import "std:string" as str;
import "std:json" as json;
local stops = str.split(readLine(), ",");
local times = json.parse(readLine());
local total = 0;
print(stops[0]);`,
        fix: ['print(stops[0]);', `if (len(times) != len(stops) - 1) {
    print("ERROR");
} else {
    for (t : times) { total = total + t; }
    print($"{stops[0]} -> {stops[len(stops) - 1]} ({total} min)");
}`]
    }, {
        title: 'Preveri načrt poti',
        intro: 'Za pot s tremi postanki potrebuješ dva časa hoje. Postanki in seznam časov v zapisu JSON so v ločenih vrsticah.',
        task: 'Če število časov ni pravilno, izpiši ERROR. Sicer izpiši pot s skupnim časom v obliki Bled -> Vrata (115 min).',
        hint: 'Primerjaj len(časi) z len(postanki) - 1. V zanki seštej čase in za cilj uporabi zadnji veljavni indeks.',
        starter: `uvozi "std:string" kot niz;
uvozi "std:json" kot json;
lokalno postanki = niz.split(preberi(), ",");
lokalno časi = json.parse(preberi());
lokalno vsota = 0;
izpiši(postanki[0]);`,
        fix: ['izpiši(postanki[0]);', `če (len(časi) != len(postanki) - 1) {
    izpiši("ERROR");
} sicer {
    za (t : časi) { vsota = vsota + t; }
    izpiši($"{postanki[0]} -> {postanki[len(postanki) - 1]} ({vsota} min)");
}`]
    })
];

export const network = [
    exercise('packet', [
        ['{"id":"A7","temp":18}', 'A7=18'], ['{"temp":-3,"id":"B2"}', 'B2=-3'], ['{"id":"C","temp":0}', 'C=0']
    ], {
        title: 'Read a sensor packet',
        intro: 'A JSON object becomes a dictionary. Use a quoted key inside brackets to read a field, wherever it appears in the object.',
        task: 'Print the sensor id, an equals sign and its temp value. A reading of zero must appear too.',
        hint: 'Read the "temp" key in a second variable and interpolate both values.',
        starter: `import "std:json" as json;
local packet = json.parse(readLine());
local id = packet["id"];
print(id);`,
        fix: ['print(id);', 'local t = packet["temp"];\nprint($"{id}={t}");']
    }, {
        title: 'Preberi podatke senzorja',
        intro: 'Objekt JSON postane slovar. Vrednost prebereš s ključem v narekovajih med oglatima oklepajema, ne glede na vrstni red polj.',
        task: 'Izpiši oznako senzorja id, enačaj in vrednost temp. Izpiši tudi meritev z vrednostjo nič.',
        hint: 'V drugo spremenljivko preberi ključ "temp". Obe vrednosti vstavi v niz.',
        starter: `uvozi "std:json" kot json;
lokalno paket = json.parse(preberi());
lokalno oznaka = paket["id"];
izpiši(oznaka);`,
        fix: ['izpiši(oznaka);', 'lokalno t = paket["temp"];\nizpiši($"{oznaka}={t}");']
    }),
    exercise('optional', [
        ['{"battery":0}', '0%'], ['{"battery":80}', '80%'], ['{}', '?'], ['{"temp":23}', '?']
    ], {
        title: 'Handle a missing field',
        intro: 'Older sensors omit the battery field. has checks whether a dictionary contains a key.',
        task: 'When battery is present, print the number followed by %. Otherwise print a question mark.',
        hint: 'Use has(data, "battery") as your condition and read the number only inside that branch.',
        starter: `import "std:json" as json;
local data = json.parse(readLine());
print("?");`,
        fix: ['print("?");', `if (has(data, "battery")) {
    local b = data["battery"];
    print($"{b}%");
} else { print("?"); }`]
    }, {
        title: 'Obravnavaj manjkajoč podatek',
        intro: 'Starejši senzorji izpustijo polje battery. Funkcija has preveri, ali slovar vsebuje ključ.',
        task: 'Če je ključ battery prisoten, izpiši število in znak %. Sicer izpiši vprašaj.',
        hint: 'Za pogoj uporabi has(podatki, "battery"). Število preberi šele v veji, kjer ključ obstaja.',
        starter: `uvozi "std:json" kot json;
lokalno podatki = json.parse(preberi());
izpiši("?");`,
        fix: ['izpiši("?");', `če (has(podatki, "battery")) {
    lokalno b = podatki["battery"];
    izpiši($"{b}%");
} sicer { izpiši("?"); }`]
    }),
    exercise('validate', [
        ['{"a":1}', 'OK'], ['null', 'OK'], ['[1,2', 'ERROR'], ['{invalid}', 'ERROR']
    ], {
        title: 'Detect a broken message',
        intro: 'A transmission can end too early. json.tryParse returns a result with an ok field so your program can handle invalid JSON.',
        task: 'Print OK for any valid JSON, including null. Print ERROR if parsing fails.',
        hint: 'Test result.ok. A null value alone cannot tell you whether parsing succeeded.',
        starter: `import "std:json" as json;
local result = json.tryParse(readLine());
if (result.value != null) { print("OK"); }
else { print("ERROR"); }`,
        fix: ['result.value != null', 'result.ok']
    }, {
        title: 'Odkrij poškodovano sporočilo',
        intro: 'Prenos se lahko prekine predčasno. Funkcija json.tryParse vrne rezultat s poljem ok, zato lahko obravnavaš napako pri branju.',
        task: 'Za vsak veljaven zapis JSON, tudi null, izpiši OK. Pri napaki izpiši ERROR.',
        hint: 'Preveri rezultat.ok. Iz same vrednosti nič ne moreš sklepati, ali je branje uspelo.',
        starter: `uvozi "std:json" kot json;
lokalno rezultat = json.tryParse(preberi());
če (rezultat.value != nič) { izpiši("OK"); }
sicer { izpiši("ERROR"); }`,
        fix: ['rezultat.value != nič', 'rezultat.ok']
    }),
    exercise('gaps', [
        ['[2,null,4,0]', '[2,4,0]'], ['[null,null]', '[]'], ['[-1,3]', '[-1,3]'], ['[]', '[]']
    ], {
        title: 'Skip lost readings',
        intro: 'The network logs null for a missing reading. A continue statement skips the rest of the current loop pass.',
        task: 'Keep every numeric reading, including zero and negative values. Print a JSON list without gaps.',
        hint: 'When a reading equals null, use continue before the push call.',
        starter: `import "std:json" as json;
local clean = list();
for (t : json.parse(readLine())) {
    push(clean, t);
}
print(json.stringify(clean));`,
        fix: ['push(clean, t);', 'if (t == null) { continue; }\n    push(clean, t);']
    }, {
        title: 'Preskoči izgubljene meritve',
        intro: 'Omrežje zapiše null za manjkajočo meritev. Stavek nadaljuj preskoči preostanek trenutnega prehoda zanke.',
        task: 'Ohrani vse številske meritve, vključno z 0 in negativnimi vrednostmi. Izpiši seznam brez vrzeli v zapisu JSON.',
        hint: 'Če je meritev enaka vrednosti nič (null), pred klicem push uporabi nadaljuj.',
        starter: `uvozi "std:json" kot json;
lokalno čiste = list();
za (t : json.parse(preberi())) {
    push(čiste, t);
}
izpiši(json.stringify(čiste));`,
        fix: ['push(čiste, t);', 'če (t == nič) { nadaljuj; }\n    push(čiste, t);']
    }),
    exercise('unique', [
        ['["A","B","A","A"]', '2'], ['["A","a"]', '2'], ['["X","X"]', '1'], ['[]', '0']
    ], {
        title: 'Count distinct sensors',
        intro: 'A dictionary stores each key once. Assigning to the same key again replaces its previous value.',
        task: 'Given a list of sensor names, print the number of different names. Uppercase and lowercase letters count separately.',
        hint: 'Start with dict() and set seen[name] to true for each name. At the end measure the dictionary.',
        starter: `import "std:json" as json;
local seen = list();
for (name : json.parse(readLine())) {
    push(seen, name);
}
print(len(seen));`,
        fix: ['list();\nfor (name : json.parse(readLine())) {\n    push(seen, name);',
            'dict();\nfor (name : json.parse(readLine())) {\n    seen[name] = true;']
    }, {
        title: 'Preštej različne senzorje',
        intro: 'Vsak ključ je v slovarju zapisan enkrat. Če istemu ključu znova prirediš vrednost, nadomesti prejšnjo.',
        task: 'Za seznam imen senzorjev izpiši število različnih imen. Velike in male črke se razlikujejo.',
        hint: 'Začni z dict() in za vsako ime nastavi videno[ime] na res. Na koncu izmeri velikost slovarja.',
        starter: `uvozi "std:json" kot json;
lokalno videno = list();
za (ime : json.parse(preberi())) {
    push(videno, ime);
}
izpiši(len(videno));`,
        fix: ['list();\nza (ime : json.parse(preberi())) {\n    push(videno, ime);',
            'dict();\nza (ime : json.parse(preberi())) {\n    videno[ime] = res;']
    }),
    exercise('frequency', [
        ['["A","B","A","A"]\nA', '3'], ['["A","B"]\nB', '1'], ['["C"]\nD', '0'], ['[]\nX', '0']
    ], {
        title: 'Build a frequency table',
        intro: 'A dictionary can keep a separate counter for each sensor. The first line lists senders. The second names a sender to look up.',
        task: 'Build the table and print how many messages came from the requested sender. Print 0 if it never sent one.',
        hint: 'Set a new counter to 0 only when the key is missing. Increment it on every visit.',
        starter: `import "std:json" as json;
local counts = dict();
for (id : json.parse(readLine())) {
    counts[id] = 1;
}
local query = readLine();
if (has(counts, query)) { print(counts[query]); }
else { print(0); }`,
        fix: ['counts[id] = 1;', 'if (not has(counts, id)) { counts[id] = 0; }\n    counts[id] = counts[id] + 1;']
    }, {
        title: 'Sestavi tabelo pogostosti',
        intro: 'V slovarju ima vsak senzor svoj števec. Prva vrstica je seznam pošiljateljev, druga pa ime iskanega pošiljatelja.',
        task: 'Sestavi tabelo in izpiši število sporočil iskanega pošiljatelja. Če ni poslal nobenega, izpiši 0.',
        hint: 'Nov števec nastavi na 0 le, če ključ še manjka. Ob vsakem obisku ga povečaj za ena.',
        starter: `uvozi "std:json" kot json;
lokalno števci = dict();
za (oznaka : json.parse(preberi())) {
    števci[oznaka] = 1;
}
lokalno ime = preberi();
če (has(števci, ime)) { izpiši(števci[ime]); }
sicer { izpiši(0); }`,
        fix: ['števci[oznaka] = 1;', 'če (ne has(števci, oznaka)) { števci[oznaka] = 0; }\n    števci[oznaka] = števci[oznaka] + 1;']
    }),
    exercise('streak', [
        ['[1,-1,-3,0,-1]', '2'], ['[-2,1,-1,-2,-3]', '3'], ['[0,2]', '0'], ['[]', '0']
    ], {
        title: 'Find the longest cold spell',
        intro: 'Keep two values while reading temperatures in order. One counts the current run of cold readings and the other remembers the longest run.',
        task: 'Print the longest sequence of consecutive temperatures below zero. Zero ends a sequence.',
        hint: 'Reset the current length in the else branch. Use math.max after each reading to retain the record.',
        starter: `import "std:json" as json;
import "std:math" as math;
local current = 0;
local best = 0;
for (t : json.parse(readLine())) {
    if (t < 0) { current = current + 1; }
    best = current;
}
print(best);`,
        fix: ['best = current;', 'else { current = 0; }\n    best = math.max(best, current);']
    }, {
        title: 'Poišči najdaljši niz mraza',
        intro: 'Med branjem temperatur po vrsti spremljaj dve vrednosti. Prva šteje trenutni niz hladnih meritev, druga pa hrani dolžino najdaljšega niza.',
        task: 'Izpiši največje število zaporednih temperatur pod ničlo. Temperatura 0 prekine niz.',
        hint: 'V veji sicer ponastavi dolžino trenutnega niza. Po vsaki meritvi z math.max ohrani rekord.',
        starter: `uvozi "std:json" kot json;
uvozi "std:math" kot math;
lokalno dolžina = 0;
lokalno rekord = 0;
za (t : json.parse(preberi())) {
    če (t < 0) { dolžina = dolžina + 1; }
    rekord = dolžina;
}
izpiši(rekord);`,
        fix: ['rekord = dolžina;', 'sicer { dolžina = 0; }\n    rekord = math.max(rekord, dolžina);']
    }),
    exercise('dashboard', [
        ['[{"id":"A","t":-2},{"id":"B","t":0},{"id":"A","t":-1}]', '2/2'],
        ['[{"id":"X","t":null},{"id":"Y","t":3}]', '1/0'], ['[{"id":"A","t":-1},{"id":"A","t":-1}]', '1/2'],
        ['[]', '0/0']
    ], {
        title: 'Build the network dashboard',
        intro: 'Each object has a sensor id and a temperature t. A null temperature means the reading was lost.',
        task: 'Print the number of distinct sensors with data, a slash, then the number of readings below zero. Count repeated cold readings.',
        hint: 'Skip missing values before recording each sensor in a dictionary. Keep a separate counter for cold readings.',
        starter: `import "std:json" as json;
local seen = dict();
local cold = 0;
for (packet : json.parse(readLine())) {
    local t = packet["t"];
    ° Process one packet. °
}
print($"{len(seen)}/{cold}");`,
        fix: ['° Process one packet. °', `if (t == null) { continue; }
    seen[packet["id"]] = true;
    if (t < 0) { cold = cold + 1; }`]
    }, {
        title: 'Pripravi pregled omrežja',
        intro: 'Vsak objekt ima oznako senzorja id in temperaturo t. Vrednost null pomeni, da se je meritev izgubila.',
        task: 'Izpiši število različnih senzorjev s podatki, poševnico in število meritev pod ničlo. Upoštevaj tudi ponovljene meritve mraza.',
        hint: 'Manjkajoče vrednosti preskoči, preden senzor dodaš v slovar. Za meritve pod ničlo uporabi ločen števec.',
        starter: `uvozi "std:json" kot json;
lokalno videno = dict();
lokalno hladne = 0;
za (paket : json.parse(preberi())) {
    lokalno t = paket["t"];
    ° Obdelaj en paket. °
}
izpiši($"{len(videno)}/{hladne}");`,
        fix: ['° Obdelaj en paket. °', `če (t == nič) { nadaljuj; }
    videno[paket["id"]] = res;
    če (t < 0) { hladne = hladne + 1; }`]
    })
];

export const robot = [
    exercise('coordinates', [
        ['[4,3]', '4,3'], ['[-1,0]', '-1,0'], ['[0,-2]', '0,-2']
    ], {
        title: 'Read a position',
        intro: 'A type gives a name to each field of a value. The rover sends its horizontal coordinate first, then its vertical coordinate.',
        task: 'Construct a Point from the pair and print the coordinates in x,y order.',
        hint: 'Point takes its arguments in field order. The first array index is zero.',
        starter: `import "std:json" as json;
type Point { x; y; }
local pair = json.parse(readLine());
local p = Point(pair[1], pair[0]);
print($"{p.x},{p.y}");`,
        fix: ['Point(pair[1], pair[0])', 'Point(pair[0], pair[1])']
    }, {
        title: 'Preberi položaj',
        intro: 'S tipom poimenujemo posamezna polja vrednosti. Robot najprej pošlje vodoravno in nato navpično koordinato.',
        task: 'Iz para sestavi točko in izpiši koordinati v vrstnem redu x,y.',
        hint: 'Konstruktor Točka sprejme argumenta po vrstnem redu polj. Prvi indeks je nič.',
        starter: `uvozi "std:json" kot json;
tip Točka { x; y; }
lokalno par = json.parse(preberi());
lokalno p = Točka(par[1], par[0]);
izpiši($"{p.x},{p.y}");`,
        fix: ['Točka(par[1], par[0])', 'Točka(par[0], par[1])']
    }),
    exercise('home', [
        ['[-3,4]', '7'], ['[2,-2]', '4'], ['[-3,-1]', '4'], ['[0,0]', '0']
    ], {
        title: 'Count steps home',
        intro: 'The rover can move one square horizontally or vertically. The type annotations say that both inputs and the result are numbers.',
        task: 'Find the fewest steps from [x,y] to [0,0] on an empty grid.',
        hint: 'Use abs on each coordinate before adding the distances. Try [-3,4].',
        starter: `import "std:json" as json;
func steps(x: number, y: number): number {
    return x + y;
}
local p = json.parse(readLine());
print(steps(p[0], p[1]));`,
        fix: ['x + y', 'abs(x) + abs(y)']
    }, {
        title: 'Preštej korake do doma',
        intro: 'Robot se lahko pomakne za eno polje vodoravno ali navpično. Oznake tipov povedo, da sta oba argumenta in rezultat števila.',
        task: 'Poišči najmanjše število korakov od [x,y] do [0,0] na prazni mreži.',
        hint: 'Za vsako koordinato posebej uporabi abs in nato seštej razdalji. Poskusi [-3,4].',
        starter: `uvozi "std:json" kot json;
func koraki(x: število, y: število): število {
    vrni x + y;
}
lokalno p = json.parse(preberi());
izpiši(koraki(p[0], p[1]));`,
        fix: ['x + y', 'abs(x) + abs(y)']
    }),
    exercise('battery', [
        ['[95,20]', '100'], ['[20,-30]', '0'], ['[70,-15]', '55'], ['[0,100]', '100']
    ], {
        title: 'Limit battery charge',
        intro: 'The input gives the current percentage and a signed change. math.clamp keeps a number inside a closed interval.',
        task: 'Apply the change and print the new battery percentage, limited to 0 through 100.',
        hint: 'Pass the sum as the first argument to math.clamp, then the lower and upper bounds.',
        starter: `import "std:json" as json;
import "std:math" as math;
local data = json.parse(readLine());
local charge = data[0] + data[1];
print(charge);`,
        fix: ['print(charge)', 'print(math.clamp(charge, 0, 100))']
    }, {
        title: 'Omeji napolnjenost baterije',
        intro: 'Vhod poda trenutni odstotek in spremembo s predznakom. Funkcija math.clamp omeji število na zaprt interval.',
        task: 'Upoštevaj spremembo in izpiši novo napolnjenost baterije v odstotkih med 0 in 100.',
        hint: 'Funkciji math.clamp kot prvi argument podaj vsoto, nato spodnjo in zgornjo mejo.',
        starter: `uvozi "std:json" kot json;
uvozi "std:math" kot math;
lokalno podatki = json.parse(preberi());
lokalno naboj = podatki[0] + podatki[1];
izpiši(naboj);`,
        fix: ['izpiši(naboj)', 'izpiši(math.clamp(naboj, 0, 100))']
    }),
    exercise('recharge', [
        ['78', '3'], ['80', '2'], ['100', '0'], ['0', '10']
    ], {
        title: 'Time a recharge',
        intro: 'A while loop checks its condition before every pass. Each minute of charging adds ten percentage points.',
        task: 'Read a starting percentage from 0 to 100. Print the number of whole minutes needed to reach at least 100.',
        hint: 'Check the condition at exactly 100. Count one minute for each pass through the loop.',
        starter: `import "std:json" as json;
local charge = json.parse(readLine());
local minutes = 0;
while (charge <= 100) {
    charge = charge + 10;
    minutes = minutes + 1;
}
print(minutes);`,
        fix: ['charge <= 100', 'charge < 100']
    }, {
        title: 'Izmeri čas polnjenja',
        intro: 'Zanka dokler preveri pogoj pred vsakim prehodom. Vsaka minuta polnjenja doda deset odstotnih točk.',
        task: 'Preberi začetno napolnjenost med 0 in 100. Izpiši, koliko celih minut je potrebnih, da doseže vsaj 100.',
        hint: 'Preveri pogoj pri natanko 100. Vsak prehod skozi zanko šteje eno minuto.',
        starter: `uvozi "std:json" kot json;
lokalno naboj = json.parse(preberi());
lokalno minute = 0;
dokler (naboj <= 100) {
    naboj = naboj + 10;
    minute = minute + 1;
}
izpiši(minute);`,
        fix: ['naboj <= 100', 'naboj < 100']
    }),
    exercise('move', [
        ['["E","N","N","W"]', '0,2'], ['["W","S","S"]', '-1,-2'], ['["E","?"]', '1,0'], ['[]', '0,0']
    ], {
        title: 'Decode directions',
        intro: 'A switch selects the case matching the current command. The rover starts at 0,0, with north pointing up.',
        task: 'Move one square for each E, W, N or S. East increases x and north increases y. Ignore unknown commands and print x,y.',
        hint: 'Add two cases for N and S. Each case ends automatically.',
        starter: `import "std:json" as json;
local x = 0;
local y = 0;
for (command : json.parse(readLine())) {
    switch (command) {
        case "E": x = x + 1;
        case "W": x = x - 1;
    }
}
print($"{x},{y}");`,
        fix: ['case "W": x = x - 1;', 'case "W": x = x - 1;\n        case "N": y = y + 1;\n        case "S": y = y - 1;']
    }, {
        title: 'Razberi smeri',
        intro: 'Stavek izberi izvede primer, ki ustreza trenutnemu ukazu. Robot začne v točki 0,0, sever je zgoraj.',
        task: 'Za vsak E, W, N ali S se premakni za eno polje. Vzhod poveča x, sever poveča y. Prezri neznane ukaze in izpiši x,y.',
        hint: 'Dodaj primera za N in S. Vsak primer se konča samodejno.',
        starter: `uvozi "std:json" kot json;
lokalno x = 0;
lokalno y = 0;
za (ukaz : json.parse(preberi())) {
    izberi (ukaz) {
        primer "E": x = x + 1;
        primer "W": x = x - 1;
    }
}
izpiši($"{x},{y}");`,
        fix: ['primer "W": x = x - 1;', 'primer "W": x = x - 1;\n        primer "N": y = y + 1;\n        primer "S": y = y - 1;']
    }),
    exercise('guard', [
        ['[0,4]', 'IN'], ['[4,0]', 'IN'], ['[-1,2]', 'OUT'], ['[2,5]', 'OUT'], ['[5,-1]', 'OUT']
    ], {
        title: 'Check the perimeter',
        intro: 'The training grid has five columns and five rows. Both coordinates must be valid at once.',
        task: 'Print IN when x and y are both between 0 and 4 inclusive. Otherwise print OUT.',
        hint: 'Combine four comparisons with and. Use a separate comparison for each boundary.',
        starter: `import "std:json" as json;
local p = json.parse(readLine());
local x = p[0];
local y = p[1];
if (x >= 0 and x < 5) { print("IN"); }
else { print("OUT"); }`,
        fix: ['x < 5', 'x < 5 and y >= 0 and y < 5']
    }, {
        title: 'Preveri meje mreže',
        intro: 'Vadbena mreža ima pet stolpcev in pet vrstic. Obe koordinati morata biti hkrati veljavni.',
        task: 'Izpiši IN, če sta x in y oba med 0 in vključno 4. Sicer izpiši OUT.',
        hint: 'Poveži štiri primerjave z operatorjem in. Za vsako mejo napiši svojo primerjavo.',
        starter: `uvozi "std:json" kot json;
lokalno p = json.parse(preberi());
lokalno x = p[0];
lokalno y = p[1];
če (x >= 0 in x < 5) { izpiši("IN"); }
sicer { izpiši("OUT"); }`,
        fix: ['x < 5', 'x < 5 in y >= 0 in y < 5']
    }),
    exercise('undo', [
        ['[3,7,-1,4]', '[3,4]'], ['[-1,-1]', '[]'], ['[5,2,-1,-1,9]', '[9]'], ['[]', '[]']
    ], {
        title: 'Undo a waypoint',
        intro: 'A stack remembers waypoints in order. push adds one at the end and pop removes the most recent one.',
        task: 'Save each nonnegative waypoint. A -1 undoes the last saved waypoint, if any. Print the remaining list as JSON.',
        hint: 'Call pop on the history when you see -1. On an empty list pop returns null.',
        starter: `import "std:json" as json;
local history = list();
for (point : json.parse(readLine())) {
    push(history, point);
}
print(json.stringify(history));`,
        fix: ['push(history, point);', 'if (point == -1) { pop(history); }\n    else { push(history, point); }']
    }, {
        title: 'Razveljavi zadnjo točko',
        intro: 'Sklad si zapomni točke po vrsti. S push dodaš točko na konec, s pop pa odstraniš zadnjo.',
        task: 'Shrani vsako nenegativno oznako točke. Pri -1 odstrani zadnjo shranjeno točko, če obstaja. Izpiši preostali seznam v zapisu JSON.',
        hint: 'Pri -1 pokliči pop na zgodovini. Če je seznam prazen, pop vrne nič.',
        starter: `uvozi "std:json" kot json;
lokalno zgodovina = list();
za (točka : json.parse(preberi())) {
    push(zgodovina, točka);
}
izpiši(json.stringify(zgodovina));`,
        fix: ['push(zgodovina, točka);', 'če (točka == -1) { pop(zgodovina); }\n    sicer { push(zgodovina, točka); }']
    }),
    exercise('mission', [
        ['5\n[[1,2],[-2,0],[1,0]]', '-1,2 @ 0'], ['2\n[[2,1],[0,1]]', '0,0 @ 2'],
        ['10\n[[-1,0],[0,-3]]', '-1,-3 @ 6'], ['0\n[]', '0,0 @ 0']
    ], {
        title: 'Complete a mission',
        intro: 'Read the energy budget and then a JSON list of displacements [dx,dy]. Each horizontal or vertical step costs one unit.',
        task: 'Start at 0,0. Stop before the first move you cannot afford. Print x,y @ energy using the remaining energy.',
        hint: 'Use abs to find the cost of each move. Compare it to the remaining energy before updating the position.',
        starter: `import "std:json" as json;
local energy = json.parse(readLine());
local x = 0;
local y = 0;
for (d : json.parse(readLine())) {
    x = x + d[0];
    y = y + d[1];
}
print($"{x},{y} @ {energy}");`,
        fix: ['x = x + d[0];', `local cost = abs(d[0]) + abs(d[1]);
    if (cost > energy) { break; }
    energy = energy - cost;
    x = x + d[0];`]
    }, {
        title: 'Dokončaj odpravo',
        intro: 'Preberi zalogo energije in nato seznam premikov [dx,dy] v zapisu JSON. Vsak vodoravni ali navpični korak porabi eno enoto.',
        task: 'Začni v točki 0,0. Ustavi se pred prvim premikom, za katerega nimaš dovolj energije. Izpiši x,y @ energija s preostalo energijo.',
        hint: 'Z abs izračunaj porabo za vsak premik. Preden spremeniš položaj, porabo primerjaj z zalogo energije.',
        starter: `uvozi "std:json" kot json;
lokalno energija = json.parse(preberi());
lokalno x = 0;
lokalno y = 0;
za (d : json.parse(preberi())) {
    x = x + d[0];
    y = y + d[1];
}
izpiši($"{x},{y} @ {energija}");`,
        fix: ['x = x + d[0];', `lokalno poraba = abs(d[0]) + abs(d[1]);
    če (poraba > energija) { prekini; }
    energija = energija - poraba;
    x = x + d[0];`]
    })
];
