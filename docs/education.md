# ArcticC pri pouku · Teaching with ArcticC

Za šest šolskih ur z razredom odpri [Pametni rastlinjak](sola.md).
Vsak par dobi slovenske začetne programe in preizkuse. Rešitve so v paketu za učitelje.

[Odpri Academy](https://arcticc-playground.clean-gecko-7746.chatgpt.site/academy.html?lang=sl#schools)
· [Prenesi dvojezični paket / Download the bilingual kit](https://arcticc-playground.clean-gecko-7746.chatgpt.site/school-kit.zip)
· [Open Academy](https://arcticc-playground.clean-gecko-7746.chatgpt.site/academy.html?lang=en#schools)

[Delovni list](https://arcticc-playground.clean-gecko-7746.chatgpt.site/worksheet-sl.html)
· [Priprava za učitelje](https://arcticc-playground.clean-gecko-7746.chatgpt.site/teacher-sl.html)
· [Worksheet](https://arcticc-playground.clean-gecko-7746.chatgpt.site/worksheet-en.html)
· [Teacher notes](https://arcticc-playground.clean-gecko-7746.chatgpt.site/teacher-en.html)

## Poskusna izvedba za šole in fakultete

Izberite eno izvedbo. Udeleženci naj že poznajo spremenljivke, primerjave in
zanke. Pri vseh treh izvedbah delajo v parih in najprej napovejo rezultat na papirju.

- **Srednja šola, 45 minut.** Pri nalogi Vzpon s kolesom dijaki razložijo,
  zakaj skupni vzpon ni nujno enak višinski razliki med ciljem in startom.
  Uporabite mapo `students/ascent-sl` in del A delovnega lista.
- **Fakulteta, 90 minut.** Študenti poiščejo najdaljšo radijsko tišino,
  nato izračunajo potrebno kapaciteto baterije v koči. Utemeljijo pravilnost
  in zahtevnost algoritma z enim prehodom. Uporabite `students/uptime-sl`,
  `students/battery-sl` in del B.
- **Projekt v paru, 60 minut.** Pri nalogi Sončni oddajnik par poveže zalogo
  energije s pošiljanjem paketov. Napove, kako vrstni red polnjenja in oddaje
  spremeni izid. Uporabite del C in `students/relay-sl`.
  [Prenos za dijake ali študente](https://arcticc-playground.clean-gecko-7746.chatgpt.site/challenge-relay-sl.zip)
  vsebuje le začetni projekt in preizkuse.

Za delo več parov z enakimi vhodnimi podatki je na voljo še
[tekmovanje v parih](challenges.md#tekmovanje-v-parih).

### Priprava učilnice

1. Prenesite in razširite paket. Na računalnike pred izvedbo namestite
   [ArcticC CLI 1.4.0](https://github.com/zannx/ArcticC/releases/tag/v1.4.0),
   .NET 10 in Python 3.10 ali novejši. Po pripravi lahko delate brez povezave.
2. V mapi izbrane rešitve, denimo `solutions/ascent-sl`, zaženite
   `python check.py` oziroma `python3 check.py`. Pričakovani rezultat je
   `6/6`. Začetni program je namenoma nedokončan.
3. V `teacher-sl.html` izberite časovni načrt. V brskalniku natisnite ustrezno stran
   datoteke `worksheet-sl.html`. Razdelite le izbrane mape iz `students/`, delovni list
   in licenco. Mapa `solutions/` je za učitelja.
4. Vsak par naj dopolni `main.arcticc`, preveri šest primerov in v
   `cases.json` doda svoj primer. Ocenite tabelo, kodo, nov preizkus in razlago
   po merilih za 10 točk. Rešitve lahko v celoti ostanejo v učilnici.

### Povratna informacija

Za izvedbo ni potrebna prijava. Po želji lahko učitelj prek
[javnega obrazca](https://github.com/zannx/ArcticC/issues/new?template=education.yml)
predlaga pilot ali sporoči opažanja. Pred uro določite merilo uspeha,
denimo število parov, ki samostojno pojasnijo svoj robni primer. Po uri
primerjajte rezultat s ciljem ter zapišite eno spremembo za naslednjo izvedbo.
Delite le anonimne skupne ugotovitve. Izpustite imena, kontakte, ustanovo,
ocene posameznikov, fotografije in izdelke udeležencev.

## Pilot a lesson at school or university

Choose one session. Students need variables, comparisons and loops. All three
sessions start with a prediction on paper and use pair programming.

- **High school, 45 minutes.** In Cycling ascent students distinguish total
  uphill gain from the change between endpoints. Use `students/ascent-en`
  and worksheet A.
- **University, 90 minutes.** Students detect the longest radio silence and
  size an off-grid battery. They justify a one-pass algorithm and its complexity.
  Use `students/uptime-en`, `students/battery-en` and worksheet B.
- **Paired project, 60 minutes.** Connect battery state to packet delivery.
  Predict how changing the order of collection and transmission affects
  the result. Use worksheet C and `students/relay-en`. The
  [student download](https://arcticc-playground.clean-gecko-7746.chatgpt.site/challenge-relay-en.zip)
  includes only the starter project and checks.

To bring pairs together for a common set of inputs, try the
[team contest](challenges.md#team-contest).

### Prepare the lab

1. Extract the kit. Install [ArcticC CLI 1.4.0](https://github.com/zannx/ArcticC/releases/tag/v1.4.0),
   .NET 10 and Python 3.10+ on each machine in advance. The lesson then runs offline.
2. Run `python check.py` or `python3 check.py` from each selected solution
   folder, for example `solutions/ascent-en`. Expect `6/6`. The starter
   intentionally fails some cases.
3. Choose the schedule in `teacher-en.html` and print the corresponding page of
   `worksheet-en.html`. Give each pair the student folders, worksheet and license.
   Keep the separate `solutions/` tree for instructors.
4. Ask each pair to complete `main.arcticc`, verify the six examples and add
   a test to `cases.json`. Score the trace, code, new test and explanation
   with the ten-point rubric. All work can remain local.

### Share what you learned

No sign-up is needed. Instructors may [propose a pilot or share feedback](https://github.com/zannx/ArcticC/issues/new?template=education.yml).
Before the session, choose a measure such as the number of pairs who can
explain their own boundary case. Compare the result with your target and
identify one change for the next group. Public feedback is optional.
Share anonymous group observations only. Omit names, contact details,
institutions, individual scores, photographs and student work.
