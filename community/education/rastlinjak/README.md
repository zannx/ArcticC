# Pametni rastlinjak

Šest šolskih ur za delo v parih. Vsaka datoteka je samostojen program. Odpri jo v ArcticC IDE ali prilepi vsebino v Playground. V polje za vhod vpiši eno vrstico s seznamom celih temperatur v °C, na primer `[28,30,27,25]`. Vsaka meritev velja pet minut.

Pred programiranjem izračunaj rezultat na papirju. Zamenjaj začetni izpis s svojo rešitvijo. Za posamezno uro zaženi `python check.py 1` in številko zamenjaj s številko ure. Za vse naloge uporabi `python check.py`. Potrebuješ Python 3.10+ in ArcticC CLI 2.2.0 na podprtem sistemu. Brez Pythona primere preveri ročno. Dopolni vsaj en svoj preizkus na uro in vsakokrat zamenjaj vlogi v paru.

## 1. Prvo merjenje

Preštej meritve. Vsaka številka predstavlja pet minut. Izpiši, koliko minut pokrivajo meritve skupaj.

Pri treh meritvah program izpiše 15. Pomnoži dolžino seznama s 5.

| Vhod | Pričakovani izpis |
| --- | --- |
| `[]` | `0` |
| `[8]` | `5` |
| `[18,19,21]` | `15` |

## 2. Opozorila

Izpiši število meritev s temperaturo vsaj 28 °C. Meritev, ki je natanko 28, prav tako šteje.

Začni s števcem 0. Znotraj zanke ga spremeni le, ko je izpolnjen pogoj.

| Vhod | Pričakovani izpis |
| --- | --- |
| `[]` | `0` |
| `[27,28,29]` | `2` |
| `[28,28,28]` | `3` |
| `[-1,27]` | `0` |

## 3. Temperaturni razpon

Izpiši razliko med najvišjo in najnižjo temperaturo. Če ni meritev, izpiši 0.

Najprej razreši prazen seznam. Začetni meji naj bosta enaki prvi temperaturi.

| Vhod | Pričakovani izpis |
| --- | --- |
| `[]` | `0` |
| `[22]` | `0` |
| `[-4,3,7,-2]` | `11` |
| `[12,21,17]` | `9` |

## 4. Najdaljša vročina

Izpiši trajanje najdaljšega neprekinjenega niza meritev pri vsaj 28 °C v minutah. Posamezna meritev traja pet minut.

Vodi dva števca. Prvi meri trenutni niz, drugi najdaljšega doslej. Premisli, kaj se zgodi ob koncu seznama.

| Vhod | Pričakovani izpis |
| --- | --- |
| `[]` | `0` |
| `[27,28,28,25,30]` | `10` |
| `[30,22,28,31,29]` | `15` |
| `[24,21]` | `0` |

## 5. Meje senzorja

Senzor meri od −10 do vključno 50 °C. Napiši funkcijo za preverjanje meritve in izpiši število neveljavnih meritev.

Izberi podatke tik zunaj obeh mej. Zavrnjeno meritev v zadnji nalogi obravnavaj kot prekinitev.

| Vhod | Pričakovani izpis |
| --- | --- |
| `[]` | `0` |
| `[-10,50]` | `0` |
| `[-11,51,50]` | `2` |
| `[55,100,999]` | `3` |

## 6. Krmilnik prezračevanja

Ventilator na začetku miruje. Po dveh zaporednih veljavnih meritvah pri vsaj 28 °C se vključi. Pri 25 °C ali manj oziroma pri neveljavni meritvi se takoj ustavi. Vmes obdrži stanje. Izpiši število vklopov in minute delovanja, ločene s poševnico. Štej tudi interval druge vroče meritve.

Vsak interval najprej posodobi niz, nato stanje in nazadnje čas. Preveri ponovni vklop in prekinitev zaradi pokvarjenega senzorja.

| Vhod | Pričakovani izpis |
| --- | --- |
| `[]` | `0/0` |
| `[28]` | `0/0` |
| `[28,28,29,27,25,31,30]` | `2/20` |
| `[29,999,30,30,51,28,28]` | `2/10` |
| `[29,25,28,27,29]` | `0/0` |
| `[28,28,25,25]` | `1/5` |
