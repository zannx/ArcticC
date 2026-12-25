# ArcticC for beginners · ArcticC za začetnike

Eight short exercises take a mountain weather station from its first signal
to a daily frost report. Each exercise runs in the browser. You can start
with the first one or jump to a topic in the table.

V osmih kratkih vajah sprogramiraj gorsko vremensko postajo od prvega
signala do dnevnega poročila o mrazu. Vsaka vaja deluje v brskalniku.
Začni s prvo ali pa v tabeli izberi temo.

## Start the playground · Zaženi igrišče

Choose a lesson below to run it in your browser. You can also
[host the playground locally](../playground/README.md#run-locally).
You can append `?lesson=frost&lang=en` to a playground URL on another host.

Izberi vajo v tabeli in jo reši v brskalniku. Igrišče lahko
[zaženeš tudi lokalno](../playground/README.md#run-locally).
Če igrišče teče na drugem strežniku, dodaj na konec njegovega naslova del
od vprašaja naprej, na primer `?lesson=frost&lang=sl`.

| # | English | Slovenščina | ArcticC |
| --- | --- | --- | --- |
| 1 | [Send a signal](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=signal&lang=en) | [Pošlji signal](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=signal&lang=sl) | `print` · `izpiši` |
| 2 | [Label a station](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=station&lang=en) | [Označi postajo](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=station&lang=sl) | `readLine` · `preberi` |
| 3 | [Plan the readings](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=samples&lang=en) | [Načrtuj meritve](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=samples&lang=sl) | `std:string` · `parseNumber` |
| 4 | [Set a frost alert](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=frost&lang=en) | [Nastavi opozorilo za mraz](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=frost&lang=sl) | `if` · `če` |
| 5 | [Measure downtime](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=minutes&lang=en) | [Izmeri trajanje izpada](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=minutes&lang=sl) | `func` · `return` · `vrni` |
| 6 | [Add up snowfall](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=snow&lang=en) | [Seštej novozapadli sneg](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=snow&lang=sl) | `std:json` · `for` · `za` |
| 7 | [Find the coldest reading](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=minimum&lang=en) | [Poišči najnižjo temperaturo](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=minimum&lang=sl) | `std:math` · `min` |
| 8 | [Build a frost report](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=report&lang=en) | [Pripravi dnevno poročilo](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=report&lang=sl) | `len` · `$"{…}"` |

## Learn by changing one thing · Spreminjaj po eno stvar

### English

1. Predict what the starter will print. Run it and compare.
2. Edit the code and check your answer against the exercise inputs.
   The checks compare the output exactly, including spaces and line breaks.
3. Try your own input. For the frost alert, try `-1`, `0` and `1`
   in separate runs. Use a decimal point for values such as `-0.5`.

### Slovenščina

1. Predvidi izpis začetnega programa. Zaženi ga in primerjaj rezultat.
2. Spremeni kodo in preveri rešitev na vhodnih podatkih vaje.
   Pri primerjavi izpisa štejejo tudi presledki in prelomi vrstic.
3. Preizkusi lastne podatke. Pri opozorilu za mraz v treh ločenih zagonih
   vnesi `-1`, `0` in `1`. Pri decimalnih številih uporabi piko, na primer `-0.5`.

## Independent project · Samostojni projekt

Save a copy of the last exercise as `report.arcticc`. Read a station name
on the first line and a JSON array of temperatures on the next. Add the
station label and the lowest reading to the report. If the array is empty,
print a dash for the minimum. Try these two examples with `arcticc run report.arcticc`.

Zadnjo vajo shrani kot `report.arcticc`. V prvi vrstici preberi ime postaje,
v drugi pa polje temperatur v zapisu JSON. Poročilu dodaj oznako postaje in
najnižjo temperaturo. Pri praznem polju namesto najnižje temperature izpiši
pomišljaj. Oba primera preizkusi z ukazom `arcticc run report.arcticc`.

| Line 1 · Prva vrstica | Line 2 · Druga vrstica | Output · Izpis |
| --- | --- | --- |
| `Bled` | `[-2,0,4,-1]` | `[Bled] 2/4 -2 °C` |
| `Vogel` | `[]` | `[Vogel] 0/0 –` |

[Language reference](language-reference.md) ·
[Slovenske ključne besede](language-reference.md#slovenian-keyword-aliases) ·
[Standard library](standard-library.md)

## Check the course from a checkout

Use the .NET 10 SDK and Node.js 24 from the repository root.

```sh
dotnet build ArcticC/ArcticC.csproj -c Release
node playground/tests/course.mjs
```

The test checks every starter and solution with `check --strict`. It runs
each program for every case, verifies the expected output in both languages
and catches starters that already pass the whole exercise. The [lesson
data](../playground/site/course.js) is shared with the playground.
