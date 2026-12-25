# Temperature converter

Start `arcticc serve .` in this folder and open the local address it
prints. Enter `21.5` and choose **Celsius to Fahrenheit** to get `70.7 °F`.
Press Ctrl+C in the terminal to stop the server.

Edit the window in `layout.arcticui` with a text editor or the ArcticC IDE.
Each button calls a function in `main.arcticc`. Put conversion formulas in
`logic.arcticc` so you can test them without a browser. Run `arcticc test`
and restart the server to try your changes.

Try adding a third button that converts Celsius to kelvin by adding 273.15.
Keep the check for temperatures below absolute zero.
