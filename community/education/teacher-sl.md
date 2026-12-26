# ArcticC za učitelje in predavatelje

Izberite 45-minutno učno uro, 90-minutne laboratorijske vaje ali 60-minutni
projekt. Udeleženci obdelajo seznam v enem prehodu. Predznanje naj vključuje
spremenljivke, primerjave in zanke.

## Pred izvedbo

- Pred odklopom iz omrežja namestite najnovejšo izdajo ArcticC CLI, .NET 10 in Python 3.10
  ali novejši. Preverite `arcticc --version` in `python --version`.
  Če je treba, namesto `python` uporabite `python3`.
- Razširite paket. V vsaki izbrani mapi `solutions/<naloga>-sl` zaženite
  `python check.py`. Pričakujte `6/6`. Ponovite v ustrezni mapi `students/`.
  Začetni program prestane strogo preverjanje kode, vendar zgreši del primerov.
- Vsakemu paru izročite zapisljivo kopijo izbranih map iz `students/`, delovni
  list in licenco. Mapo `solutions/` prihranite za zaključno razpravo.
  Natisnite del A, B ali C. Račun, GitHub in internetna povezava niso potrebni.
- Če ukaz `arcticc` ni na poti PATH, uporabite
  `python check.py --arcticc "/pot/do/arcticc"`. Ob skladenjski napaki se
  preverjanje ustavi pred primeri. Odvečen izpis povzroči napačen rezultat.
  Pri delu na papirju naj pari ročno sledijo izvedbi in izmenjajo napovedi.

## A · Srednja šola · Vzpon s kolesom · 45 minut

**Cilj** — Razlikovati skupni vzpon od razlike med končno in začetno višino.
Razdelite `students/ascent-sl`. Za pripravo lahko uporabite vaji iz sklopov
Vremenska postaja (`snow`) in Načrt poti (`ascent`). Izziv sprejme tudi prazno polje.

| Minute | Potek učne ure |
| --- | --- |
| 0–5 | Narišite pot s spustom. Ali imata poti z enakim začetkom in ciljem lahko različen skupni vzpon? |
| 5–12 | Izpolnite tabelo A. Katera meritev je izhodišče po spustu? |
| 12–27 | Prvi v paru piše kodo, drugi pojasnjuje sprotno vsoto. Po prvem preizkusu zamenjata vlogi. |
| 27–37 | Preverite vseh šest primerov. Dodajte primer, ki razkrije napačno izhodišče. |
| 37–45 | Primerjajte rešitve. Vsak pojasni prvo meritev in pot brez meritev. |

**Rešitev** — Pri `[10,16,12,12,17]` so posamezni dvigi 6, 0, 0 in 5 m.
Ob 4 m spusta dobimo izpis `11/4`. Cilj je 7 m nad začetkom. Prva meritev določi
izhodišče. Po vsakem odseku, tudi po spustu, shranimo trenutno višino.
Na poti `[6,1,6]` dobimo `5/5`. V dodatni nalogi je največji
posamezni dvig v tabeli 6 m, na ravni poti pa 0 m.

## B · Fakulteta · Spremljanje oddaljene postaje · 90 minut

**Cilj** — Zasnovati algoritem z enim prehodom, utemeljiti invarianto in
preveriti robni primer. Razdelite `students/uptime-sl` in `students/battery-sl`.
Za pripravo sta primerni vaji iz sklopov Mreža senzorjev (`streak`) in
Vremenska postaja (`minimum`).

| Minute | Potek vaj |
| --- | --- |
| 0–10 | Primerjajte najdaljši niz ničel s številom vseh ničel. Določite prvo minuto. |
| 10–30 | V parih rešite Radijsko tišino. Poiščite najkrajši primer, ki razkrije napako ob izenačenju. |
| 30–40 | Z drugim parom si izmenjajte nov preizkus. Pojasnite, zakaj šteje tudi niz ob koncu. |
| 40–53 | Sledite spremembam energije. Narišite ničelno črto in premaknite celoten graf. |
| 53–73 | Rešite nalogo Baterija v koči. Preverite zaporedje samih pozitivnih ali negativnih sprememb. |
| 73–85 | Dokažite minimalnost, ocenite čas in pomnilnik ter poskusite dodatno nalogo. |
| 85–90 | Lokalno zberite tabelo, nov preizkus in razlago. |

**Rešitev** — Za `[0,0,4,0,0]` dobimo `1/2`. Rekord spremenimo le ob daljšem
nizu. Začetek dobimo tako, da od trenutne minute odštejemo dolžino niza in
prištejemo ena. Pri `[3,-5,4,-3]` so sprotne vsote z začetno ničlo 0, 3, −2,
2, −1. Začetna zaloga 2 Wh premakne minimum na nič. Manjša zaloga po drugi uri
ne zadošča. Najvišja premaknjena vrednost je 5 Wh, zato je izpis `2/5`.
Kapaciteta 4 Wh ne zadošča. Oba algoritma porabita O(n) časa in O(1)
dodatnega pomnilnika poleg prebranega polja.

## C · Projekt v paru · Sončni oddajnik · 60 minut

**Cilj** — Povezati omejeno zalogo energije z radijsko oddajo. Napovedati,
kdaj sprememba vrstnega reda korakov spremeni izid. Razdelite mapo
`students/relay-sl`. Uporabite spodnja merila. Projekt je lahko nadgradnja
dela B ali samostojna vaja.

| Minute | Dejavnost |
| --- | --- |
| 0–10 | Narišite baterijo s šestimi polji. Pobarvajte dve polji. Pred programiranjem izpolnite tabelo. |
| 10–20 | V paru razložite, kaj se zgodi pri zalogi natanko 3 Wh in pri presežku nad 6 Wh. |
| 20–40 | Dopolnite zanko. Prvi v paru sledi zalogi, drugi šteje pakete in minute tišine. Po preverjanju zamenjajte vlogi. |
| 40–53 | Izmenjajte preizkus z drugim parom. Poiščite vhod, pri katerem se pokaže napačen vrstni red korakov. |
| 53–60 | Razložite vpliv zavržene energije in napovejte rezultat pri drugi kapaciteti. |

**Rešitev** — Pri vhodu `[0,1,7,0,2,0,1]` je ob upoštevanju kapacitete
zaloga po polnjenju 2, 3, 6, 3, 2, 2, 3 Wh. Po morebitni oddaji ostane
2, 0, 3, 0, 2, 2, 0 Wh. Pakete pošljemo v minutah 2, 3, 4 in 7.
Najdlje je tišina v peti in šesti minuti, zato je izpis `4/2`.
Za `[1]` bi poskus oddaje pred polnjenjem dal `0/1` namesto `1/0`.
Pri `[10,0,0]` dobimo s kapaciteto 6 Wh rezultat `2/1`, s kapaciteto
9 Wh pa `3/0`. Ob koncu vsake minute je v prvotni bateriji med 0 in
3 Wh. Za en prehod porabimo O(n) časa in O(1) dodatnega pomnilnika
poleg vhodnega polja.

## Ocenjevanje · 10 točk za izbrano izvedbo

| Dokazilo | Točke |
| --- | --- |
| Pravilna tabela in enote oziroma številčenje | 2 |
| Šest izvirnih primerov za vsako nalogo in splošna rešitev | 4 |
| Nov robni primer z utemeljeno napovedjo | 2 |
| Razlaga izhodišča, invariante z zahtevnostjo ali vrstnega reda korakov | 2 |

Pri vajah razdelite štiri točke za programiranje enakomerno med nalogi.
Po poskusni izvedbi zabeležite trajanje, pogosto oviro in en predlog izboljšave.
Pri prostovoljni povratni informaciji uporabite le anonimne skupne rezultate.
