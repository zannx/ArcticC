namespace ArcticC.Projects;

internal static class VisualLayoutInspector
{
    internal const string PagePath = "/?inspect=1";
    internal const string EventPath = "/event?inspect=1";
    internal const string ScriptPath = "/layout-inspector.js";
    internal const string StatePath = "/layout-inspector-state";
    internal const string ConstraintPath = VisualConstraintBrowser.ScriptPath + "?inspect=1";

    internal const string Panel = """
        <details id="arctic-layout-inspector" open>
          <summary>Pregledovalnik postavitve</summary>
          <div class="inspector-content">
            <p id="inspector-diagnostic" role="status" hidden></p>
            <button type="button" id="inspector-pick" aria-pressed="false">Izberi na strani</button>
            <nav aria-label="Drevo gradnikov">
              <ul id="inspector-widgets"></ul>
            </nav>
            <section aria-label="Mere izbranega gradnika">
              <p id="inspector-selected"></p>
              <dl class="inspector-metrics" aria-label="Koordinate glede na vidno polje v slikovnih pikah">
                <dt>X</dt><dd id="inspector-x">—</dd>
                <dt>Y</dt><dd id="inspector-y">—</dd>
                <dt>Širina</dt><dd id="inspector-width">—</dd>
                <dt>Višina</dt><dd id="inspector-height">—</dd>
              </dl>
            </section>
          </div>
        </details>
        <div id="arctic-inspector-outline" aria-hidden="true" hidden></div>
        """;

    internal const string Styles = """
        <style>
        #arctic-layout-inspector {
            box-sizing: border-box; margin: 1rem auto 0; width: min(100%, 39rem);
            border-radius: .65rem; border: 1px solid #48697d; background: #101e2b; color: #e9f4f8;
            font: .9rem/1.35 system-ui, sans-serif; color-scheme: dark;
        }
        #arctic-layout-inspector summary { cursor: pointer; font-weight: 650; padding: .8rem; }
        .inspector-content { max-height: 47dvh; overflow: auto; padding: .15rem .8rem .85rem; }
        .inspector-content nav { margin: .55rem 0; }
        .inspector-content ul { list-style: none; margin: .15rem 0; padding: 0 0 0 .7rem; }
        #inspector-widgets { padding-left: 0; }
        .inspector-content ul ul { border-left: 1px solid #48697d; margin-left: .35rem; }
        .inspector-content button {
            display: block; min-height: 1.85rem; max-width: 100%; padding: .25rem .4rem; overflow-wrap: anywhere;
            background: transparent; color: inherit; border: 1px solid transparent; text-align: left;
        }
        .inspector-content button:hover, .inspector-content button[aria-pressed=true] {
            color: #f0fffb; background: #24495b; border-color: #60958e;
        }
        #inspector-pick { border-color: #48697d; }
        #inspector-selected { font-weight: 600; }
        #inspector-diagnostic { overflow-wrap: anywhere; color: #ffd18c; margin: .25rem 0 .65rem; }
        .inspector-metrics { display: grid; grid-template-columns: auto 1fr auto 1fr; gap: .45rem .6rem; margin: .3rem 0 0; }
        .inspector-metrics dd { margin: 0; font-variant-numeric: tabular-nums; }
        #arctic-inspector-outline {
            position: fixed; box-sizing: border-box; outline: 2px solid #458ee3; outline-offset: -2px;
            box-shadow: inset 0 0 0 4px #fff9; pointer-events: none; z-index: 9998;
        }
        @media (min-width: 62rem) {
            body[data-layout-inspector] { --inspector-dock: clamp(17rem, 28vw, 23rem); padding-right: var(--inspector-dock); }
            #arctic-layout-inspector {
                position: fixed; z-index: 9999; inset: .7rem .7rem auto auto; max-height: calc(100dvh - 1.4rem);
                width: calc(var(--inspector-dock) - 1.4rem); margin: 0;
            }
            .inspector-content { max-height: calc(100dvh - 5rem); }
            body[data-layout-inspector] #arctic-form-maximized:checked ~ main.arctic-form {
                right: var(--inspector-dock); width: auto !important;
            }
        }
        @media (max-width: calc(62rem - 1px)) {
            body[data-layout-inspector]:has(#arctic-form-maximized:checked) #arctic-layout-inspector {
                position: fixed; z-index: 9999; right: .6rem; bottom: .6rem; width: min(22rem, calc(100% - 1.2rem));
            }
        }
        </style>
        """;

    internal const string Script = """
        "use strict";

        function installLayoutInspector() {
            const panel = document.getElementById("arctic-layout-inspector");
            const tree = document.getElementById("inspector-widgets");
            const outline = document.getElementById("arctic-inspector-outline");
            const pick = document.getElementById("inspector-pick");
            const label = document.getElementById("inspector-selected");
            const metrics = ["x", "y", "width", "height"].map(name => document.getElementById("inspector-" + name));
            const selector = "[data-arctic-widget]";
            const widgets = Array.from(document.querySelectorAll(selector));
            const nodes = new Map();
            const styleChanges = new MutationObserver(schedule);
            const sizeChanges = new ResizeObserver(schedule);
            let selected;
            let pending = 0;
            let picking = false;
            const key = "arcticc.layoutInspector.selected";
            let saved = null;
            try { saved = sessionStorage.getItem(key); } catch { }

            for (const widget of widgets) {
                const parent = widget.parentElement?.closest(selector);
                const parentEntry = nodes.get(parent);
                let children = tree;
                if (parentEntry) {
                    if (!parentEntry.children)
                        parentEntry.children = parentEntry.item.appendChild(document.createElement("ul"));
                    children = parentEntry.children;
                }

                const item = children.appendChild(document.createElement("li"));
                const action = item.appendChild(document.createElement("button"));
                action.type = "button";
                action.setAttribute("aria-pressed", "false");
                const { arcticKind, arcticLabel, arcticName } = widget.dataset;
                const name = arcticLabel && arcticLabel !== arcticKind ? arcticKind + " · " + arcticLabel : arcticKind;
                action.textContent = arcticName && arcticName !== arcticLabel ? name + " (" + arcticName + ")" : name;
                action.addEventListener("click", () => select(widget));
                nodes.set(widget, { item, action });
            }

            function select(widget) {
                if (selected) {
                    nodes.get(selected).action.setAttribute("aria-pressed", "false");
                    sizeChanges.unobserve(selected);
                }
                selected = widget;
                if (widget) {
                    const { action } = nodes.get(widget);
                    action.setAttribute("aria-pressed", "true");
                    label.textContent = action.textContent;
                    sizeChanges.observe(widget);
                    try { sessionStorage.setItem(key, widget.dataset.arcticWidget); } catch { }
                }
                schedule();
            }

            function schedule() {
                if (!panel.open || document.hidden) { outline.hidden = true; return; }
                if (!pending) pending = requestAnimationFrame(update);
            }

            function update() {
                pending = 0;
                if (!panel.open || document.hidden) { outline.hidden = true; return; }
                const rectangle = selected?.getClientRects().length ? selected.getBoundingClientRect() : null;
                const values = rectangle ? [rectangle.x, rectangle.y, rectangle.width, rectangle.height] : [];
                for (let index = 0; index < metrics.length; index++) {
                    const text = rectangle ? Number(values[index].toFixed(1)).toLocaleString("sl-SI") + " px" : "—";
                    if (metrics[index].textContent !== text) metrics[index].textContent = text;
                }
                outline.hidden = !rectangle || rectangle.width <= 0 || rectangle.height <= 0;
                if (!outline.hidden) {
                    const style = outline.style;
                    [style.left, style.top, style.width, style.height] = values.map(value => value + "px");
                }
            }

            function setPicking(value) {
                picking = value;
                pick.setAttribute("aria-pressed", value ? "true" : "false");
                pick.textContent = value ? "Klikni gradnik za izbiro (Esc prekliče)" : "Izberi na strani";
            }

            panel.addEventListener("toggle", () => { if (!panel.open) setPicking(false); schedule(); });
            pick.addEventListener("click", () => setPicking(!picking));
            document.addEventListener("click", event => {
                if (!picking || !(event.target instanceof Element) || panel.contains(event.target)) return;
                const widget = event.target.closest(selector);
                if (!nodes.has(widget)) return;
                event.preventDefault();
                event.stopImmediatePropagation();
                setPicking(false);
                select(widget);
            }, true);
            document.addEventListener("keydown", event => {
                if (picking && event.key === "Escape") setPicking(false);
            });
            document.addEventListener("change", schedule);
            document.addEventListener("visibilitychange", schedule);
            window.addEventListener("resize", schedule);
            window.addEventListener("scroll", schedule, true);

            if (widgets.length) {
                const root = widgets[0];
                // Observe layout changes within the application, never the inspector's own overlay updates.
                styleChanges.observe(root, { subtree: true, attributes: true, childList: true,
                    attributeFilter: ["style", "class", "hidden"] });
                select(widgets.find(widget => widget.dataset.arcticWidget === saved) ?? root);
            }
        }

        function refreshSavedProject() {
            const diagnostic = document.getElementById("inspector-diagnostic");
            const version = Number(document.body.dataset.layoutInspector);
            const draftKey = "arcticc.layoutInspector.draft";
            const inputs = [...document.querySelectorAll('main form input[type=text][name], main form textarea[name]')];
            let submitting = false;
            let reloading = false;

            try {
                const saved = sessionStorage.getItem(draftKey);
                if (saved !== null) {
                    sessionStorage.removeItem(draftKey);
                    const drafts = new Map(JSON.parse(saved));
                    for (const input of inputs) {
                        const draft = drafts.get(input.name);
                        if (typeof draft?.value !== "string") continue;
                        input.value = draft.value;
                        if (draft.focused) input.focus({ preventScroll: true });
                        input.setSelectionRange(draft.start, draft.end, draft.direction);
                    }
                }
            } catch { }

            document.querySelector("main form")?.addEventListener("submit", () => { submitting = true; });

            async function check() {
                try {
                    if (document.hidden || submitting) return;
                    const response = await fetch("/layout-inspector-state", { cache: "no-store" });
                    if (!response.ok || submitting || document.hidden) return;
                    const state = await response.json();
                    if (submitting || document.hidden) return;

                    const message = state.diagnostic ? "Zadnja shranjena različica ima napako. " + state.diagnostic : "";
                    if (diagnostic.textContent !== message) diagnostic.textContent = message;
                    diagnostic.hidden = !message;
                    if (!(Number.isSafeInteger(state.version) && state.version > version)) return;

                    if (inputs.length) {
                        try {
                            sessionStorage.setItem(draftKey, JSON.stringify(inputs.map(input => [input.name, {
                                value: input.value,
                                start: input.selectionStart,
                                end: input.selectionEnd,
                                direction: input.selectionDirection,
                                focused: document.activeElement === input,
                            }])));
                        } catch { return; }
                    }
                    location.replace("/?inspect=1");
                    reloading = true;
                } catch {
                    // A stopped preview leaves the open application and input available.
                } finally {
                    if (!reloading && !submitting) setTimeout(check, 1200);
                }
            }

            setTimeout(check, 500);
        }

        installLayoutInspector();
        refreshSavedProject();
        """;
}
