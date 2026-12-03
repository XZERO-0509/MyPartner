# Hidden Calculator Design Specification (`v1.1.8.0`)

**Date:** 2026-12-04  
**Status:** Approved  
**Target Scope:** `MyPartner.Host` + `MyPartner.UI` (100% Offline)

---

## 1. Overview & Intent

Daily-use desktop calculator inside MyPartner's Dynamic Island with an unobtrusive, low-opacity trigger so it stays one click or hotkey away without cluttering the top 6-tab navigation bar.

## 2. Approaches Considered & Selected

- **Selected — Option 2: Bottom-Right Subtle Micro-Trigger + Global Hotkey (`Ctrl+Alt+C`)**
  - Keeps the top 6-tab pill bar (`Live`, `Focus`, `Agenda`, `Notes`, `Shelf`, `System`) completely unchanged.
  - Places a discrete 25%-opacity calculator icon at the bottom-right corner of `ExpandedCard` (brightening on hover/focus) and reserves this corner slot for future quick-access tools (e.g., Translator).
  - Global hotkey (`Ctrl+Alt+C`, configurable in **Settings → Behavior & Monitors**) toggles the calculator directly from anywhere (including summoning over fullscreen when permitted).

## 3. Modes & Capabilities

1. **Standard (`Std`)**
   - Basic arithmetic (`+`, `−`, `×`, `÷`, `%`, `±`, parentheses `( )`, decimal input), keyboard/numpad entry (`Enter` = evaluate, `Backspace`, `Delete`), 1-click Copy result, and a 10-item clickable session history.
2. **Scientific (`Sci`)**
   - Angle unit toggle (`DEG` / `RAD`), trigonometric functions (`sin`, `cos`, `tan`, `asin`, `acos`, `atan`), `log`, `ln`, `√`, `x²`, `xʸ`, `1/x`, `|x|`, `n!`, and constants (`π`, `e`), with implicit multiplication support (`2π`, `2(3+4)`).
3. **Programmer (`Prog`)**
   - Pure `BigInt` integer evaluation across selectable bit widths (`QWORD` 64-bit, `DWORD` 32-bit, `WORD` 16-bit, `BYTE` 8-bit).
   - Live 4-row base readout (`HEX`, `DEC`, `OCT`, `BIN`) with clickable base switching (converting the current value cleanly) and per-row quick Copy.
   - Smart radix-gated keypad (invalid digits for the active radix are disabled) + integer operators (`+`, `−`, `×`, `÷`, `MOD`, `±`) and bitwise operations (`AND`, `OR`, `XOR`, `NOT`, `<<`, `>>`).

## 4. Security & UX Guardrails

- **Zero Dynamic Code Execution:** Built strictly with a custom tokenizer and recursive-descent parser in `calculatorEngine.ts` — zero `eval`, `new Function`, or unsafe DOM sinks.
- **Anti-Collapse Protection:** Auto-collapse on pointer leave is suspended while `isCalculatorOpen` is true so keyboard/mouse calculation never drops mid-expression.
- **Layered `Escape` Behavior:** Pressing `Escape` while the calculator is open closes the calculator first and returns to the active Island tab; pressing `Escape` again collapses the Island.
- **Localization & Controls:** Localized across all 9 UI languages (`en`, `id`, `ja`, `ko`, `zh`, `vi`, `es`, `fr`, `de`) with an enable/disable toggle in **Settings → Modules**.
