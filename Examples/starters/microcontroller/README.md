# LED beacon

Run `arcticc run main.arcticc` to simulate one second of output. Two
150 ms flashes repeat every second. Edit `timings` in `main.arcticc` to
change the pattern. Each pair is an on time and an off time in whole
milliseconds from 1 to 60000. Run `arcticc test` to check the simulator
and code generator.

## Try it on an Arduino Uno

Run `arcticc run main.arcticc -- sketch`. Copy the printed code into a new
Arduino IDE sketch, select Arduino Uno and click **Verify**. The sketch
uses the built-in LED and repeats the pattern in `loop()`.

With a POSIX shell or PowerShell 7 and an installed Arduino CLI with the
AVR platform, build in a **new** folder using these commands.

~~~sh
mkdir Beacon
arcticc run main.arcticc -- sketch > Beacon/Beacon.ino
arduino-cli compile --fqbn arduino:avr:uno Beacon
~~~

ArcticC runs on your computer. The Arduino toolchain compiles the generated
C++ for the board. The commands leave the connected device unchanged.
