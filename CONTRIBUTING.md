# Build something with ArcticC

Start with [the interpreter](README.md), the [playground](playground/README.md)
or a [VS Code build](docs/lsp.md). English and Slovenian examples are welcome.

## Your first project

1. Choose a problem you can check with a small input. For example, compare
   the run times of your own program or measure a sensor's time above a limit.
   The [community projects](community/README.md) include CSV inputs, reference
   output and tests. Their MIT license permits reuse with the notice.
2. Run `arcticc check --strict main.arcticc` and `arcticc run main.arcticc`.
   Add at least one test for missing or incorrect input. Document the expected
   result, the ArcticC version, and any dependencies. Keep secrets and personal
   measurements out of sample data.
3. For an independent project, choose a license, keep real sources in
   `.arcticc` files, commit the package lock and explain how to restore it.
   You can use the `arcticc` GitHub topic to help readers find the project.
   Share the public repository and what you built using the **Project showcase**
   issue form if you would like feedback.

### Prvi projekt

V [spletnem urejevalniku](playground/README.md) izberi **Slovenščina**.
V seznam dodaj novo meritev in preveri rezultat. Za naslednji korak uporabi
[primer obdelave meritev](community/README.md) s svojimi podatki. Če želiš
projekt predstaviti, v obrazec **Project showcase** dodaj povezavo, kratek
opis in navodila za zagon. Primerom odstrani osebne podatke in gesla.

## Improve the tools

| Change | How to check it |
| --- | --- |
| Missing token or wrong highlight | Add a minimal example in [the grammar tests](editors/grammar/README.md), run them and repackage the [extension](docs/lsp.md). |
| Library or example | Include a reproducible input, assertions and expected output. Run `python community/build_registry.py --native` with GCC. Use a new version for published package changes. |
| Interpreter or browser | Run `dotnet test ArcticC.sln -c Release` and the [browser suite](playground/README.md). |
| Language detection | Follow the [Linguist kit](linguist/README.md) in a separate upstream checkout. |

Keep contributions focused and retain each component's [license](LICENSING.md).
For a bug report, include the smallest program that reproduces the issue,
the output you expected, the actual output, the platform and tool versions.

GitHub recognition depends on sustained independent use. A showcase entry
helps people discover an application. It does not establish Linguist eligibility.
Avoid duplicate projects, artificial file splits and relabeling unrelated code.
