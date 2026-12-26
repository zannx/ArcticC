# Pametni rastlinjak

Šest učnih ur po 45 minut za srednje šole. Pari iz meritev temperature zgradijo program, ki odloča, kdaj naj se vključi ventilator. Učenci potrebujejo osnovno poznavanje števil in primerjav. Vsa koda je v slovenščini.

[Začetne datoteke za učence](https://arcticc-playground.clean-gecko-7746.chatgpt.site/rastlinjak.zip) · [Paket za učitelje z rešitvami](https://arcticc-playground.clean-gecko-7746.chatgpt.site/school-kit.zip) · [Spletni urejevalnik](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lang=sl)

## Priprava učilnice

Prenosa sta del spletne gradnje 2.2.0. V učiteljskem paketu je učni načrt za tiskanje v datoteki `program-sl.html`. Gradiva so v mapah `students/rastlinjak` in `solutions/rastlinjak`. Pred poukom preverite primere v mapi z rešitvami. Učencem razdelite le začetne datoteke. Za delo brez interneta vnaprej namestite ArcticC 2.2.0 in po želji Python 3.10 ali novejši.

1. Odprite `ura1.arcticc`. V spletnem urejevalniku vsebino prekopirajte v polje za program.
2. V polje za vhod vnesite `[21,28,30]`. Vsako število pokriva pet minut. Prva naloga naj izpiše `15`.
3. V terminalu lahko v mapi s programom zaženete `arcticc run --safe ura1.arcticc` in prilepite isto vrstico. Za avtomatsko preverjanje uporabite `python check.py 1`. Ukaz `python check.py` preveri vseh 25 primerov naenkrat. Kjer je Python dostopen z ukazom `python3`, uporabite tega.
4. Preverjalnik zaganja lokalne datoteke z omejitvami. Na sistemih brez podpore za ta način uporabite spletni urejevalnik in tabelo pričakovanih izpisov. Za preverjanje tuje rešitve uporabljajte svojo kopijo preverjalnika, nikoli skript, ki jih oddajo učenci.

Učenci delajo z izmišljenimi podatki. Za sodelovanje ne potrebujejo računa GitHub ali javne objave.

## Potek pouka

Vsako uro namenite 5 minut napovedi, 10 minut ročni rešitvi, 20 minut programiranju, 5 minut preizkušanju in 5 minut razlagi. Učenca pri vsaki uri zamenjata vlogo programerja in pregledovalca.

| Ura | Cilj | Vprašanje za zaključek |
| --- | --- | --- |
| 1. Prvo merjenje | Prebrati seznam in pretvoriti število meritev v minute. | Kaj pomeni prazen seznam? |
| 2. Opozorila | Prešteti meritve pri vsaj 28 °C. | Kam sodi natanko 28 °C? |
| 3. Razpon | Poiskati najmanjšo in največjo vrednost v enem prehodu. | Kako niz negativnih meritev vpliva na izbiro začetne vrednosti? |
| 4. Najdaljša vročina | Razlikovati trenutni niz od najdaljšega. | Kaj se zgodi, če je najdaljši niz na koncu? |
| 5. Meje senzorja | Napisati funkcijo, ki zavrne vrednosti zunaj intervala od −10 do 50. | Katera štiri števila preverijo obe meji? |
| 6. Prezračevanje | Sestaviti krmilnik s pomnilnikom in pojasniti spremembe stanja. | Pri 27 °C je ventilator včasih vključen. Zakaj? |

## Sklepni preizkus

Ventilator miruje do druge zaporedne vroče meritve. Od 26 do 27 °C ohrani stanje, pri največ 25 °C ali okvari senzorja se izključi. Pari pred zagonom izpolnijo naslednjo sled.

| Temperatura | Zaporedne vroče meritve | Deluje | Skupne minute delovanja |
| --- | --- | --- | --- |
| 28 | 1 | ne | 0 |
| 28 | 2 | da | 5 |
| 29 | 3 | da | 10 |
| 27 | 0 | da | 15 |
| 25 | 0 | ne | 15 |
| 31 | 1 | ne | 15 |
| 30 | 2 | da | 20 |

Program izpiše `2/20`. Kot razširitev naj vsak par spremeni dolžino intervala na tri minute in utemelji, kaj ostane enako.

## Vrednotenje

Od desetih točk so štiri namenjene pravilnim rezultatom, dve obravnavi mejnih primerov, dve razlagi stanja ventilatorja, ena razumljivim imenom in ena lastnemu preizkusu s pričakovanim rezultatom. Za povratno informacijo zabeležite, pri kateri nalogi se je par ustavil in kakšno razlago je potreboval.
