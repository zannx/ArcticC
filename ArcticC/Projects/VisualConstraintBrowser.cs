using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArcticC.Projects;

internal static class VisualConstraintBrowser
{
    internal const string ScriptPath = "/constraint-layout.js";

    private static readonly JsonSerializerOptions PlanJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters =
        {
            new JsonStringEnumConverter<VisualConstraintSizing>(JsonNamingPolicy.CamelCase),
            new JsonStringEnumConverter<VisualConstraintChainStyle>(JsonNamingPolicy.CamelCase),
        },
    };

    internal static string SerializePlan(VisualConstraintLayout plan) =>
        JsonSerializer.Serialize(new
        {
            Horizontal = plan.Horizontal.Select(SerializeStep),
            Vertical = plan.Vertical.Select(SerializeStep),
        }, PlanJson);

    private static object SerializeStep(VisualConstraintStep step) => new
    {
        step.Index, step.Near, step.Far, step.NearMargin, step.FarMargin, step.Bias, step.Sizing, step.Size,
        step.Barrier, step.Chain, step.SuppliedByChain,
    };

    internal const string Styles = """
        <style>
        form:has(.constraint-layout), .stack:not(.stack-horizontal):has(> .constraint-layout) {
            min-width: 0; grid-template-columns: minmax(0, 1fr);
        }
        .constraint-layout {
            box-sizing: border-box; position: relative; width: 100%; max-width: 100%; min-width: 0;
            height: var(--constraint-available-height, calc(100dvh - 2rem));
            max-height: var(--constraint-available-height, calc(100dvh - 2rem));
            overflow: hidden;
        }
        .constraint-layout[data-arranged] > .constraint-slot {
            box-sizing: border-box; position: absolute; display: flow-root; overflow: hidden;
        }
        .constraint-slot > * { box-sizing: border-box; max-width: 100%; }
        .constraint-slot[data-width-arranged] > * { width: 100% !important; min-width: 0; }
        .constraint-slot[data-height-arranged] > * { height: 100% !important; min-height: 0; }
        .constraint-slot[data-height-arranged] > .constraint-layout { max-height: 100%; }
        .constraint-slot[data-height-arranged] > label { grid-template-rows: minmax(0, 1fr); }
        .constraint-slot[data-height-arranged] > label:not(.input-without-label) { grid-template-rows: auto minmax(0, 1fr); }
        .constraint-slot[data-height-arranged] > label > :is(input, textarea) {
            height: 100% !important; min-height: 0; max-width: 100%;
        }
        .constraint-slot[data-height-arranged] > label:not(.input-without-label) > :is(input, textarea) { grid-row: 2; }
        .constraint-slot :focus-visible { outline-offset: -3px; }
        </style>
        """;

    internal const string Script = """
        "use strict";

        // The server compiles the ordered VisualConstraintStep arrays, including validated
        // sibling indexes. Keep this integer pass in sync with VisualConstraintLayout.ArrangeAxis.
        function arrangeAxis(extent, steps, measure) {
            const parentSize = Math.max(0, extent);
            const result = Array(steps.length).fill({ start: 0, size: 0 });
            function coordinate(target) {
                if (target.index === -1) return target.farEdge ? parentSize : 0;
                const edge = result[target.index];
                return target.farEdge ? edge.start + edge.size : edge.start;
            }
            for (const step of steps) {
                if (step.suppliedByChain) continue;
                if (step.barrier) {
                    const { targets, farEdge, margin } = step.barrier;
                    const combine = farEdge ? Math.max : Math.min;
                    const edge = targets.map(coordinate).reduce((left, right) => combine(left, right));
                    result[step.index] = { start: edge + (farEdge ? margin : -margin), size: 0 };
                    continue;
                }
                const near = step.near ? coordinate(step.near) + step.nearMargin : null;
                const far = step.far ? coordinate(step.far) - step.farMargin : null;
                const both = near !== null && far !== null;
                const available = both ? Math.max(0, far - near) : 0;
                if (step.chain) {
                    arrangeChain(step.chain, near, available, step.bias, result, measure);
                    continue;
                }
                const size = step.sizing === "match" ? available :
                    step.sizing === "fixed" ? step.size : Math.max(0, measure(step.index));
                const start = both ? near + Math.trunc(Math.max(0, available - size) * step.bias / 100) :
                    near ?? (far !== null ? far - size : 0);
                result[step.index] = { start, size };
            }
            return result;
        }

        function arrangeChain(chain, start, available, bias, result, measure) {
            const count = chain.members.length;
            let occupied = chain.gap * (count - 1);
            let totalWeight = 0;
            const sizes = chain.members.map(member => {
                let size = 0;
                if (member.sizing === "match") totalWeight += member.weight;
                else size = member.sizing === "fixed" ? member.size : Math.max(0, measure(member.index));
                occupied += size + member.nearMargin + member.farMargin;
                return size;
            });
            let free = Math.max(0, available - occupied);
            const scale = (value, numerator, denominator) => Math.trunc(value * numerator / denominator);
            if (totalWeight > 0) {
                let previous = 0;
                let weight = 0;
                for (let index = 0; index < count; index++) {
                    const member = chain.members[index];
                    if (member.sizing !== "match") continue;
                    weight += member.weight;
                    const boundary = scale(free, weight, totalWeight);
                    sizes[index] = boundary - previous;
                    previous = boundary;
                }
                free = 0;
            }

            for (let index = 0; index < count; index++) {
                const member = chain.members[index];
                const size = sizes[index];
                const offset = chain.style === "packed" ? scale(free, bias, 100) :
                    chain.style === "spreadInside" ? scale(free, index, count - 1) : scale(free, index + 1, count + 1);
                start += member.nearMargin;
                result[member.index] = { start: start + offset, size };
                start += size + member.farMargin + chain.gap;
            }
        }

        function layout(container, plan, slots) {
            if (container.clientWidth <= 0 || container.clientHeight <= 0) return;
            container.setAttribute("data-arranged", "");
            for (const slot of slots) {
                slot.removeAttribute("data-width-arranged");
                slot.removeAttribute("data-height-arranged");
                slot.style.width = "max-content";
                slot.style.height = "auto";
            }
            const horizontal = arrangeAxis(container.clientWidth, plan.horizontal,
                index => Math.ceil(slots[index].getBoundingClientRect().width));
            for (let index = 0; index < slots.length; index++) {
                const { start, size } = horizontal[index];
                slots[index].style.left = start + "px";
                slots[index].style.width = size + "px";
                slots[index].setAttribute("data-width-arranged", "");
            }
            const vertical = arrangeAxis(container.clientHeight, plan.vertical,
                index => Math.ceil(slots[index].getBoundingClientRect().height));
            for (let index = 0; index < slots.length; index++) {
                const { start, size } = vertical[index];
                slots[index].style.top = start + "px";
                slots[index].style.height = size + "px";
                slots[index].setAttribute("data-height-arranged", "");
            }
        }

        function initializeConstraintLayouts() {
            const layouts = Array.from(document.querySelectorAll("[data-constraint-layout]"));
            if (layouts.length === 0) return;
            const main = document.querySelector("main");
            const heading = main.querySelector(":scope > header, :scope > h1");
            const formClient = main.querySelector(":scope > .arctic-form-client");
            const maximized = document.getElementById("arctic-form-maximized");

            // Derive the available height from the viewport and window chrome.
            // Measuring the outer window's resulting height would feed the panel's own size back into its layout.
            function updateAvailableHeight() {
                function insets(element) {
                    const style = getComputedStyle(element);
                    return [style.paddingTop, style.paddingBottom, style.borderTopWidth, style.borderBottomWidth]
                        .reduce((sum, value) => sum + (Number.parseFloat(value) || 0), 0);
                }
                const headingStyle = getComputedStyle(heading);
                const headingHeight = heading.getBoundingClientRect().height +
                    (Number.parseFloat(headingStyle.marginTop) || 0) + (Number.parseFloat(headingStyle.marginBottom) || 0);
                const viewport = window.innerHeight - (maximized?.checked ? 0 : insets(document.body));
                const windowHeight = maximized?.checked ? viewport : Math.min(viewport, Number.parseFloat(main.style.height) || viewport);
                const available = windowHeight - insets(main) - (formClient ? insets(formClient) : 0) - headingHeight;
                const size = Math.max(0, Math.floor(available)) + "px";
                const style = main.style;
                if (style.getPropertyValue("--constraint-available-height") !== size)
                    style.setProperty("--constraint-available-height", size);
            }

            const resolved = new Map(layouts.map(container =>
                [container, { plan: JSON.parse(container.dataset.constraintLayout), slots: Array.from(container.children) }]));
            const observer = new ResizeObserver(entries => {
                for (const { target } of entries) {
                    const { plan, slots } = resolved.get(target);
                    layout(target, plan, slots);
                }
            });
            const chromeObserver = new ResizeObserver(updateAvailableHeight);
            chromeObserver.observe(heading);
            window.addEventListener("resize", updateAvailableHeight);
            maximized?.addEventListener("change", updateAvailableHeight);
            updateAvailableHeight();
            for (const container of layouts) observer.observe(container);
        }

        initializeConstraintLayouts();
        """;
}
