# Delovni list ArcticC · Meritve po vrsti

Delajta v paru. Izberita del A, B ali C. V mapi vsake naloge preberita `README.md`,
uredita `main.arcticc` in zaženita `python check.py`. Program prebere eno polje
JSON v eni vrstici. Izpišita le zahtevani rezultat. Če vajin sistem uporablja
`python3`, ga uporabita namesto `python`. Ohranita vse začetne primere.

## A · Vzpon s kolesom · 45 minut

Odprita `students/ascent-sl`. Kolesarski števec na vsaki kontrolni točki
zabeleži višino v metrih. Izpišita skupni vzpon in spust kot nenegativni števili,
ločeni s poševnico. Pri eni meritvi ali praznem polju je rezultat `0/0`. Najprej izpolnita tabelo za `[10,16,12,12,17]`.

| Višina | Prejšnja višina | Dvig na odseku | Skupni vzpon | Skupni spust |
| --- | --- | --- | --- | --- |
| 10 | — | — | 0 | 0 |
| 16 | ______ | ______ | ______ | ______ |
| 12 | ______ | ______ | ______ | ______ |
| 12 | ______ | ______ | ______ | ______ |
| 17 | ______ | ______ | ______ | ______ |

1. Koliko višje od začetka je cilj? ______ m. Koliko metrov vzpona je bilo na poti? ______ m.
2. Katero višino si mora program zapomniti po spustu? Zakaj? ____________________
3. Zamenjajta izračun dolžine. Preverita vseh šest primerov. Rezultat ____ / 6.
4. Napovejta izpis za `[6,1,6]`. ______. V `cases.json` dodajta drugo pot
   kot objekt oblike `{"input":"[1,3]","output":"2/0"}`. Objekte ločita z vejico.

**Dodatna naloga** — V kopiji programa poiščita največji dvig med sosednjima
točkama. V zgornji tabeli je največji dvig ______ m. Kaj se zgodi na ravni poti?

---

## B · Spremljanje oddaljene postaje · 90 minut

### Radijska tišina

V `students/uptime-sl` vsako število pomeni število paketov v eni minuti.
Za najdaljši neprekinjeni niz ničel izpišita `začetek/dolžina`. Ob izenačenju
izberita prvi niz. Minute štejeta od 1. Če ni tišine, izpišita `0/0`.
Pred pisanjem programa izpolnita tabelo za `[0,0,4,0,0]`.

| Minuta | 1 | 2 | 3 | 4 | 5 |
| --- | --- | --- | --- | --- | --- |
| Trenutna dolžina | ____ | ____ | ____ | ____ | ____ |
| Začetek rekorda | ____ | ____ | ____ | ____ | ____ |
| Dolžina rekorda | ____ | ____ | ____ | ____ | ____ |

Zakaj bi bila posodobitev rekorda ob izenačenju napačna? ____________________
Dodajta primer, ko se niz konča v zadnji minuti. Rezultat ____ / 7.

### Baterija v koči

V `students/battery-sl` vsako število pomeni urno spremembo energije v Wh.
Shraniti morata ves presežek. Poiščita najmanjšo začetno zalogo, pri kateri
energija nikoli ne pade pod nič, in najmanjšo potrebno kapaciteto pri tej
zalogi. Izpišita `zaloga/kapaciteta`. Za prazno polje izpišita `0/0`.

| Ura | 0 | 1 | 2 | 3 | 4 |
| --- | --- | --- | --- | --- | --- |
| Sprememba | — | +3 | −5 | +4 | −3 |
| Vsota pri začetni ničli | 0 | ____ | ____ | ____ | ____ |
| Stanje pri najmanjši zalogi | ____ | ____ | ____ | ____ | ____ |

1. Katera ura pokaže, da manjša zaloga ne zadošča? ______. Katera določi kapaciteto? ______.
2. Kaj pomeni vsaka spremenljivka po k meritvah? Kako se z večanjem k spreminja poraba pomnilnika? ____________________
3. Dodajta robni primer. Pred preverjanjem utemeljita napoved. Rezultat ____ / 7.

**Dodatna naloga** — Ali bi ob drugačni začetni zalogi zadoščala kapaciteta
4 Wh? Utemeljita odgovor. ____________________

---

## C · Sončni oddajnik · 60 minut

Odprita `students/relay-sl`. Oddajnik ima na začetku 2 Wh v bateriji s
kapaciteto 6 Wh. Vsako minuto zbere sončno energijo in nato poskusi poslati
en paket. Preberita polje JSON z nenegativnimi celimi števili, ki podajajo
zbrano energijo v Wh po minutah.

1. Prištejta zbrano energijo in zavrzita presežek nad 6 Wh.
2. Če je na voljo vsaj 3 Wh, pošljita en paket in odštejta 3 Wh.
   Sicer oddajnik ostane tih in ničesar ne porabi.
3. Na koncu izpišita `paketi/najdaljšaTišina`. Tišina pomeni niz zaporednih
   minut brez poslanega paketa. Pri praznem polju izpišita `0/0`.

### Napoved pred programiranjem

| Minuta | 1 | 2 | 3 | 4 | 5 | 6 | 7 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Zbrano (Wh) | 0 | 1 | 7 | 0 | 2 | 0 | 1 |
| Po omejitvi na 6 Wh | ___ | ___ | ___ | ___ | ___ | ___ | ___ |
| Poslan paket? | ___ | ___ | ___ | ___ | ___ | ___ | ___ |
| Preostanek (Wh) | ___ | ___ | ___ | ___ | ___ | ___ | ___ |
| Trenutna tišina (min) | ___ | ___ | ___ | ___ | ___ | ___ | ___ |

Napovedani izpis ______. Kdaj zavržemo energijo? ____________________

### Preizkus vrstnega reda

1. Skupaj dopolnita `main.arcticc`. Zaženita `python check.py`. Rezultat ____ / 6.
2. Oddajnik poskusi poslati paket pred polnjenjem. Kako se spremeni
   rezultat za `[1]`? ____________________
3. Zamenjajta vlogi. V `cases.json` dodajta svoj primer in razložita,
   katero napako odkrije. ____________________ Novi rezultat ____ / 7.

**Dodatna naloga** — Pri `[10,0,0]` napovejta rezultat za baterijo s
kapaciteto 9 Wh. V kakšnem območju je lahko zaloga ob koncu vsake minute
pri prvotni bateriji s kapaciteto 6 Wh? ____________________
