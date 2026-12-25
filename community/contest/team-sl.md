# ArcticC na terenu · Navodila za par

Preverita `arcticc --version` in `python --version`. Po potrebi uporabita
`python3`. Za reševanje imata 40 minut. Vrstni red nalog izberita sama.

1. Odprita mapo naloge. Preberita `README.md`, uredita `main.arcticc`
   in v isti mapi zaženita `python check.py`. Vsak program prebere eno
   vrstico s poljem JSON in izpiše dve celi števili, ločeni s poševnico.
   Izpustita presledke in dodatne vrstice.
2. Postopek ponovita za vse mape `ascent`, `uptime` in `battery`.
   Imen map ne spreminjajta. Datoteko JSON, ki jo ob koncu reševanja
   dobita od organizatorja, shranita ob `play.py`.
3. V tej mapi zaženita `python play.py round-42.json 7`. Uporabita prejeto
   ime datoteke in svojo številko namesto 7. Zaganjajta le lastno kodo,
   ki ji zaupata. Če CLI ni na poti PATH, dodajta
   `--arcticc "/absolutna/pot/do/arcticc"`.
4. V `team-7.json` preverita dvanajst odgovorov. Ob napaki izvajanja ali
   nepravilni obliki izpisa se namesto odgovora zapiše `null`. Pred novim
   poskusom staro datoteko prestavita drugam. Oddajta samo zadnjo datoteko
   JSON s svojo številko. Izpustita imena in osebne podatke.

Vsak pravilen odgovor prinese eno točko, vsaka naloga največ štiri. Pri
izenačenju si pari delijo mesto. Pripravita razlago robnega primera.
