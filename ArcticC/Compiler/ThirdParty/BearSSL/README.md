# BearSSL 0.6

The files in `inc` and `src` and the MIT license are verbatim from the [upstream BearSSL 0.6 release](https://bearssl.org/bearssl-0.6.tar.gz). The archive SHA-256 is `6705bba1714961b41a728dfc5debbe348d2966c117649392f8c8139efc83ff14`.

The selected sources provide the TLS 1.2 client, X.509 certificate decoding, ECDHE, RSA and ECDSA signature verification, AES-GCM, and the required hash and big-integer routines. `BearSslUnity.c` supplies the freestanding memory functions and keeps the selected source files compatible with ArcticC's single-translation-unit kernel build. The TLS transport supplies entropy and establishes peer trust. The original license is included in each kernel image that uses BearSSL.
