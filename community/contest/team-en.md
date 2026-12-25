# ArcticC field station · Team instructions

Check `arcticc --version` and `python --version`. You may need `python3`.
Work in pairs for 40 minutes. Solve the tasks in any order.

1. Open a folder. Read `README.md`, edit `main.arcticc` and run `python check.py`
   in that folder. Each program reads one line containing a JSON array
   and prints two integers separated by a slash. Omit spaces and extra lines.
2. Repeat for `ascent`, `uptime` and `battery`. Keep the original folder names.
   When the organizer provides the round JSON, save it next to `play.py`.
3. From that folder run `python play.py round-42.json 7`. Use the actual
   filename and your assigned number instead of 7. Only run code you trust
   and wrote yourselves. To specify a CLI outside PATH, append
   `--arcticc "/absolute/path/to/arcticc"`.
4. Check `team-7.json` for twelve answers. A failed run or a malformed
   output gives `null` for that case. Move the old file aside before
   trying again. Submit only the final JSON with your assigned number.
   Leave out names and personal data.

One point per correct answer, four per task. Ties share a rank. Be ready
to explain a boundary case in your own words.
