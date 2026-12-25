# ArcticC na terenu · Izvedba 60-minutnega tekmovanja

Tekmovanje poteka brez internetne povezave. Vsak par napiše tri programe v
ArcticC za obdelavo meritev poti, paketov in baterije. Parom dodelite različne
številke od 1 do 999. Vsi dobijo enake podatke in čas. Prijava ni potrebna.

## Pred začetkom

Na računalnik organizatorja namestite Python 3.10 ali novejši. Na računalnike
ekip namestite še .NET 10 in ArcticC CLI 1.2.0 ali novejši. Pred tekmovanjem
izvedite poskusni krog. Po potrebi zamenjajte `python` s `python3`.

1. Razširite paket. V mapi s skripto `score.py` zaženite `python score.py prepare 42`.
   Nastane datoteka `round-42.json`. Za vsako izvedbo izberite novo številko med
   1 in 999999. Z isto številko in različico paketa dobite enake vhode.
2. Vsakemu paru izročite kopijo mape `teams/sl` ali `teams/en` in licenco MIT.
   Navodila so v datoteki README. Skripta za točkovanje ostane pri organizatorju.
3. Na svojem računalniku ustvarite prazno mapo `entries` zunaj mape s skriptami
   za pare. Sprejmite le datoteko JSON za dodeljeno številko. Sami jo shranite
   pod to številko. V tej mapi ne sme biti skript ali drugih podatkov.

## Potek

| Minute | Dejavnost |
| --- | --- |
| 0–5 | Razdelite številke, izberite jezik in preverite orodja. |
| 5–45 | Pari rešujejo tri naloge v poljubnem vrstnem redu. Na polovici zamenjajo vlogi. |
| 45–55 | Razdelite datoteko JSON s podatki kroga. Vsak par zažene svojo kodo in odda eno datoteko z odgovori. |
| 55–60 | Izračunajte uvrstitve. En par naj pojasni izbiro med enako dolgimi nizi tišine. |

## Točkovanje

V ukazu `python score.py rank 42 entries` uporabite številko svojega kroga.
Vsak pravilen odgovor je vreden eno točko. Vsaka naloga ima štiri primere,
skupaj je možnih 12 točk. Napačen ali manjkajoč odgovor (`null`) prinese nič
točk. Pari z enakim seštevkom si delijo mesto, denimo 1, 1, 3. Pri izenačenju
je najprej izpisana nižja številka para. Ob neveljavni oddaji ali napačnem
krogu se točkovanje ustavi. Zahtevajte popravek. Na par upoštevajte eno
končno datoteko.

Za točkovanje uporabite izvirni paket, ki bere samo odgovore JSON.
Na računalniku organizatorja nikoli ne poganjajte prejetih skript ali kode
tekmovalcev. Gre za vadbo pod nadzorom. Točke merijo pravilnost odgovorov.
Avtorstva z njimi ni mogoče potrditi. V živo preverite še razlago para.
Rezultate hranite lokalno, po pogovoru oddane datoteke izbrišite.
