using System;
using System.Collections.Generic;
using System.Linq;
using OpenTabletDriver.Desktop.Reflection;

namespace OpenTabletArtist.Domain;

/// <summary>A preset pack assigning shortcuts to a tablet's express keys (Button 1–4+).</summary>
public sealed record TabletButtonPreset(
    string Id,
    string AppKey,
    string Title,
    string Description,
    IReadOnlyList<AuxBinding> Buttons);

/// <summary>One slot in a pen barrel-button preset: either the native Adaptive Barrel Switch or a shortcut.</summary>
public sealed record PenPresetSlot(bool UseDefaultAction, AuxBinding? Shortcut = null)
{
    public static PenPresetSlot Default() => new(true);
    public static PenPresetSlot Key(string key, bool ctrl = false, bool shift = false, bool alt = false) =>
        new(false, new AuxBinding(AuxKind.Keyboard, new AuxCombo(ctrl, shift, alt, key),
            AuxKeyBinding.None, AuxKeyBinding.None));
    public static PenPresetSlot CtrlHold() =>
        new(false, new AuxBinding(AuxKind.Keyboard, new AuxCombo(true, false, false, AuxKeyBinding.None),
            AuxKeyBinding.None, AuxKeyBinding.None));
    public static PenPresetSlot ShiftHold() =>
        new(false, new AuxBinding(AuxKind.Keyboard, new AuxCombo(false, true, false, AuxKeyBinding.None),
            AuxKeyBinding.None, AuxKeyBinding.None));
    public static PenPresetSlot AltHold() =>
        new(false, new AuxBinding(AuxKind.Keyboard, new AuxCombo(false, false, true, AuxKeyBinding.None),
            AuxKeyBinding.None, AuxKeyBinding.None));
    public static PenPresetSlot Mouse(string button) =>
        new(false, new AuxBinding(AuxKind.Mouse, AuxCombo.Unbound, button, AuxKeyBinding.None));
}

/// <summary>A preset pack for pen barrel buttons grouped under a target application.</summary>
public sealed record PenButtonPreset(
    string Id,
    string AppKey,
    string Title,
    string Description,
    IReadOnlyList<PenPresetSlot> Slots);

/// <summary>Application tab metadata shared across Tablet Buttons and Pen Buttons preset bars.</summary>
public sealed record ButtonPresetApp(string Key, string Name);

public enum ButtonPresetOrder
{
    None,
    Forward,
    Reversed,
}

/// <summary>Curated per-app preset packs for tablet express keys and pen barrel buttons.</summary>
public static class ButtonPresets
{
    private static AuxBinding Key(string key, bool ctrl = false, bool shift = false, bool alt = false) =>
        new(AuxKind.Keyboard, new AuxCombo(ctrl, shift, alt, key), AuxKeyBinding.None, AuxKeyBinding.None);

    private static AuxBinding CtrlHold() =>
        new(AuxKind.Keyboard, new AuxCombo(true, false, false, AuxKeyBinding.None),
            AuxKeyBinding.None, AuxKeyBinding.None);

    private static AuxBinding ShiftHold() =>
        new(AuxKind.Keyboard, new AuxCombo(false, true, false, AuxKeyBinding.None),
            AuxKeyBinding.None, AuxKeyBinding.None);

    private static AuxBinding AltHold() =>
        new(AuxKind.Keyboard, new AuxCombo(false, false, true, AuxKeyBinding.None),
            AuxKeyBinding.None, AuxKeyBinding.None);

    private static AuxBinding Mouse(string button) =>
        new(AuxKind.Mouse, AuxCombo.Unbound, button, AuxKeyBinding.None);

    private static AuxBinding Scroll(string direction, int amount = AuxKeyBinding.DefaultScrollAmount) =>
        new(AuxKind.Scroll, AuxCombo.Unbound, AuxKeyBinding.None, direction, amount);

    public static IReadOnlyList<ButtonPresetApp> Apps { get; } =
    [
        new("krita", "Krita"),
        new("photoshop", "Photoshop"),
        new("csp", "Clip Studio"),
        new("blender", "Blender"),
        new("gimp", "GIMP"),
        new("aseprite", "Aseprite"),
        new("figma", "Figma"),
        new("general", "General"),
    ];

    public static ButtonPresetApp? TryFindApp(string? key) =>
        Apps.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));

    public static ButtonPresetApp FindApp(string? key) =>
        TryFindApp(key) ?? Apps[0];

    public static IReadOnlyList<TabletButtonPreset> TabletPresets { get; } =
    [
        // Krita
        new("tab-krita-color", "krita", "Erase + Color",
            "B1: Eraser (E) · B2: Color Selector (Shift + I) · B3: Undo (Ctrl + Z) · B4: Pan (Space) · B5: Brush - ([) · B6: Brush + (])",
            [Key("E"), Key("I", shift: true), Key("Z", ctrl: true), Key("Space"), Key("LeftBracket"), Key("RightBracket")]),
        new("tab-krita", "krita", "Draw Essentials",
            "B1: Undo (Ctrl + Z) · B2: Redo (Ctrl + Shift + Z) · B3: Pan (Space) · B4: Eraser (E) · B5: Zoom Out (Ctrl + -) · B6: Zoom In (Ctrl + =)",
            [Key("Z", ctrl: true), Key("Z", ctrl: true, shift: true), Key("Space"), Key("E"), Key("Minus", ctrl: true), Key("Equal", ctrl: true)]),
        new("tab-krita-brush", "krita", "Brush & Color Picker",
            "B1: Brush Smaller ([) · B2: Brush Larger (]) · B3: Color Picker (P) · B4: Eraser (E) · B5: Undo (Ctrl + Z) · B6: Pan (Space)",
            [Key("LeftBracket"), Key("RightBracket"), Key("P"), Key("E"), Key("Z", ctrl: true), Key("Space")]),
        new("tab-krita-mirror", "krita", "Mirror & Layer",
            "B1: Mirror View (M) · B2: New Layer (Insert) · B3: Undo (Ctrl + Z) · B4: Deselect (Ctrl + Shift + A) · B5: Pan (Space) · B6: Brush (B)",
            [Key("M"), Key("Insert"), Key("Z", ctrl: true), Key("A", ctrl: true, shift: true), Key("Space"), Key("B")]),
        new("tab-krita-canvas", "krita", "Freehand & Canvas",
            "B1: Freehand Brush (B) · B2: Eraser (E) · B3: Reset Rotation (5) · B4: Mirror View (M) · B5: Undo (Ctrl + Z) · B6: Pan (Space)",
            [Key("B"), Key("E"), Key("D5"), Key("M"), Key("Z", ctrl: true), Key("Space")]),

        // Photoshop
        new("tab-ps-color", "photoshop", "Erase + Eyedropper",
            "B1: Eraser (E) · B2: Hold Eyedropper (Alt) · B3: Undo (Ctrl + Z) · B4: Pan (Space) · B5: Brush - ([) · B6: Brush + (])",
            [Key("E"), AltHold(), Key("Z", ctrl: true), Key("Space"), Key("LeftBracket"), Key("RightBracket")]),
        new("tab-ps", "photoshop", "Draw Essentials",
            "B1: Undo (Ctrl + Z) · B2: Hold Eyedropper (Alt) · B3: Pan (Space) · B4: Eraser (E) · B5: Zoom Out (Ctrl + -) · B6: Zoom In (Ctrl + =)",
            [Key("Z", ctrl: true), AltHold(), Key("Space"), Key("E"), Key("Minus", ctrl: true), Key("Equal", ctrl: true)]),
        new("tab-ps-tools", "photoshop", "Picker Tool & Brush",
            "B1: Eyedropper Tool (I) · B2: Eraser (E) · B3: Brush Smaller ([) · B4: Brush Larger (]) · B5: Undo (Ctrl + Z) · B6: Pan (Space)",
            [Key("I"), Key("E"), Key("LeftBracket"), Key("RightBracket"), Key("Z", ctrl: true), Key("Space")]),
        new("tab-ps-retouch", "photoshop", "Swap Color & Rotate",
            "B1: Swap Colors (X) · B2: Deselect (Ctrl + D) · B3: Rotate View (R) · B4: Undo (Ctrl + Z) · B5: Pan (Space) · B6: Brush (B)",
            [Key("X"), Key("D", ctrl: true), Key("R"), Key("Z", ctrl: true), Key("Space"), Key("B")]),
        new("tab-ps-select", "photoshop", "Lasso & Transform",
            "B1: Brush (B) · B2: Lasso (L) · B3: Free Transform (Ctrl + T) · B4: Undo (Ctrl + Z) · B5: Deselect (Ctrl + D) · B6: Pan (Space)",
            [Key("B"), Key("L"), Key("T", ctrl: true), Key("Z", ctrl: true), Key("D", ctrl: true), Key("Space")]),

        // Clip Studio Paint
        new("tab-csp-color", "csp", "Erase + Eyedropper",
            "B1: Eraser (E) · B2: Hold Eyedropper (Alt) · B3: Undo (Ctrl + Z) · B4: Pan (Space) · B5: Brush - ([) · B6: Brush + (])",
            [Key("E"), AltHold(), Key("Z", ctrl: true), Key("Space"), Key("LeftBracket"), Key("RightBracket")]),
        new("tab-csp-trans", "csp", "Transparent + Picker",
            "B1: Transparent Color (C) · B2: Hold Eyedropper (Alt) · B3: Undo (Ctrl + Z) · B4: Redo (Ctrl + Y) · B5: Pan (Space) · B6: Eraser (E)",
            [Key("C"), AltHold(), Key("Z", ctrl: true), Key("Y", ctrl: true), Key("Space"), Key("E")]),
        new("tab-csp", "csp", "Draw Essentials",
            "B1: Undo (Ctrl + Z) · B2: Redo (Ctrl + Y) · B3: Pan (Space) · B4: Eraser (E) · B5: Zoom Out (Ctrl + -) · B6: Zoom In (Ctrl + =)",
            [Key("Z", ctrl: true), Key("Y", ctrl: true), Key("Space"), Key("E"), Key("Minus", ctrl: true), Key("Equal", ctrl: true)]),
        new("tab-csp-lineart", "csp", "Pen, Fill & Deselect",
            "B1: Pen (P) · B2: Lasso / Marquee (M) · B3: Fill Bucket (G) · B4: Deselect (Ctrl + D) · B5: Undo (Ctrl + Z) · B6: Eraser (E)",
            [Key("P"), Key("M"), Key("G"), Key("D", ctrl: true), Key("Z", ctrl: true), Key("E")]),
        new("tab-csp-size", "csp", "Brush Size & Swap Color",
            "B1: Brush Smaller ([) · B2: Brush Larger (]) · B3: Swap Main/Sub Color (X) · B4: Transparent (C) · B5: Undo (Ctrl + Z) · B6: Pan (Space)",
            [Key("LeftBracket"), Key("RightBracket"), Key("X"), Key("C"), Key("Z", ctrl: true), Key("Space")]),

        // Blender
        new("tab-blender-paint", "blender", "Sample Color & Brush",
            "B1: Sample Color (Shift + X) · B2: Brush Radius (F) · B3: Undo (Ctrl + Z) · B4: Redo (Ctrl + Shift + Z) · B5: Size - ([) · B6: Size + (])",
            [Key("X", shift: true), Key("F"), Key("Z", ctrl: true), Key("Z", ctrl: true, shift: true), Key("LeftBracket"), Key("RightBracket")]),
        new("tab-blender-sculpt", "blender", "Sculpt & History",
            "B1: Brush Radius (F) · B2: Size - ([) · B3: Size + (]) · B4: Undo (Ctrl + Z) · B5: Hold Smooth (Shift) · B6: Hold Invert (Ctrl)",
            [Key("F"), Key("LeftBracket"), Key("RightBracket"), Key("Z", ctrl: true), ShiftHold(), CtrlHold()]),
        new("tab-blender-nav", "blender", "Sculpt Nav & Smooth",
            "B1: Orbit (Middle Click) · B2: Hold Smooth (Shift) · B3: Hold Invert (Ctrl) · B4: Brush Radius (F) · B5: Undo (Ctrl + Z) · B6: Redo (Ctrl + Shift + Z)",
            [Mouse("Middle"), ShiftHold(), CtrlHold(), Key("F"), Key("Z", ctrl: true), Key("Z", ctrl: true, shift: true)]),
        new("tab-blender-gp", "blender", "Strength & Smooth",
            "B1: Brush Radius (F) · B2: Brush Strength (Shift + F) · B3: Hold Smooth (Shift) · B4: Undo (Ctrl + Z) · B5: Redo (Ctrl + Shift + Z) · B6: Mode Switch (Tab)",
            [Key("F"), Key("F", shift: true), ShiftHold(), Key("Z", ctrl: true), Key("Z", ctrl: true, shift: true), Key("Tab")]),
        new("tab-blender-view", "blender", "Orthographic Views",
            "B1: Front (Numpad 1) · B2: Right (Numpad 3) · B3: Top (Numpad 7) · B4: Mode Switch (Tab) · B5: Camera View (Numpad 0) · B6: Orbit (Middle Click)",
            [Key("Keypad1"), Key("Keypad3"), Key("Keypad7"), Key("Tab"), Key("Keypad0"), Mouse("Middle")]),

        // GIMP
        new("tab-gimp-color", "gimp", "Erase + Picker",
            "B1: Eraser (Shift + E) · B2: Color Picker (O) · B3: Undo (Ctrl + Z) · B4: Redo (Ctrl + Y) · B5: Brush - ([) · B6: Brush + (])",
            [Key("E", shift: true), Key("O"), Key("Z", ctrl: true), Key("Y", ctrl: true), Key("LeftBracket"), Key("RightBracket")]),
        new("tab-gimp-brush", "gimp", "Brush & Size",
            "B1: Paintbrush (P) · B2: Brush Smaller ([) · B3: Brush Larger (]) · B4: Eraser (Shift + E) · B5: Undo (Ctrl + Z) · B6: Pan (Space)",
            [Key("P"), Key("LeftBracket"), Key("RightBracket"), Key("E", shift: true), Key("Z", ctrl: true), Key("Space")]),
        new("tab-gimp-retouch", "gimp", "Colors & Select None",
            "B1: Swap Colors (X) · B2: Default Colors (D) · B3: Select None (Ctrl + Shift + A) · B4: Undo (Ctrl + Z) · B5: Pan (Space) · B6: Color Picker (O)",
            [Key("X"), Key("D"), Key("A", ctrl: true, shift: true), Key("Z", ctrl: true), Key("Space"), Key("O")]),
        new("tab-gimp-view", "gimp", "Pan & Zoom",
            "B1: Pan (Space) · B2: Zoom In (=) · B3: Zoom Out (-) · B4: 100% Zoom (1) · B5: Undo (Ctrl + Z) · B6: Redo (Ctrl + Y)",
            [Key("Space"), Key("Equal"), Key("Minus"), Key("D1"), Key("Z", ctrl: true), Key("Y", ctrl: true)]),

        // Aseprite
        new("tab-ase-color", "aseprite", "Erase + Eyedropper",
            "B1: Eraser (E) · B2: Hold Eyedropper (Alt) · B3: Undo (Ctrl + Z) · B4: Pan (Space) · B5: Pencil (B) · B6: Eyedropper (I)",
            [Key("E"), AltHold(), Key("Z", ctrl: true), Key("Space"), Key("B"), Key("I")]),
        new("tab-ase-tools", "aseprite", "Pixel Tools",
            "B1: Pencil (B) · B2: Eraser (E) · B3: Paint Bucket (G) · B4: Marquee (M) · B5: Undo (Ctrl + Z) · B6: Pan (Space)",
            [Key("B"), Key("E"), Key("G"), Key("M"), Key("Z", ctrl: true), Key("Space")]),
        new("tab-ase-anim", "aseprite", "Frames & History",
            "B1: Prev Frame (,) · B2: Next Frame (.) · B3: Undo (Ctrl + Z) · B4: Redo (Ctrl + Y) · B5: Play / Pause (Enter) · B6: Pan (Space)",
            [Key("Comma"), Key("Period"), Key("Z", ctrl: true), Key("Y", ctrl: true), Key("Enter"), Key("Space")]),
        new("tab-ase-view", "aseprite", "Picker & Swap Color",
            "B1: Eyedropper (I) · B2: Deselect (Ctrl + D) · B3: Swap Colors (X) · B4: Pan (Space) · B5: Undo (Ctrl + Z) · B6: Eraser (E)",
            [Key("I"), Key("D", ctrl: true), Key("X"), Key("Space"), Key("Z", ctrl: true), Key("E")]),

        // Figma
        new("tab-figma-design", "figma", "Design Essentials",
            "B1: Move Tool (V) · B2: Frame Tool (F) · B3: Pen Tool (P) · B4: Undo (Ctrl + Z) · B5: Pan (Space) · B6: Eyedropper (I)",
            [Key("V"), Key("F"), Key("P"), Key("Z", ctrl: true), Key("Space"), Key("I")]),
        new("tab-figma-color", "figma", "Eyedropper & History",
            "B1: Eyedropper (I) · B2: Undo (Ctrl + Z) · B3: Redo (Ctrl + Shift + Z) · B4: Pan (Space) · B5: Move Tool (V) · B6: Duplicate (Ctrl + D)",
            [Key("I"), Key("Z", ctrl: true), Key("Z", ctrl: true, shift: true), Key("Space"), Key("V"), Key("D", ctrl: true)]),
        new("tab-figma-edit", "figma", "Copy, Paste & Group",
            "B1: Copy (Ctrl + C) · B2: Paste (Ctrl + V) · B3: Group (Ctrl + G) · B4: Duplicate (Ctrl + D) · B5: Undo (Ctrl + Z) · B6: Delete",
            [Key("C", ctrl: true), Key("V", ctrl: true), Key("G", ctrl: true), Key("D", ctrl: true), Key("Z", ctrl: true), Key("Delete")]),
        new("tab-figma-view", "figma", "Zoom & Toggle UI",
            "B1: 100% Zoom (Shift + 0) · B2: Zoom to Fit (Shift + 1) · B3: Pan (Space) · B4: Toggle UI (Ctrl + \\) · B5: Zoom Out (Ctrl + -) · B6: Zoom In (Ctrl + =)",
            [Key("D0", shift: true), Key("D1", shift: true), Key("Space"), Key("Backslash", ctrl: true), Key("Minus", ctrl: true), Key("Equal", ctrl: true)]),

        // General / Browser
        new("tab-editing", "general", "Edit & Undo",
            "B1: Undo (Ctrl + Z) · B2: Copy (Ctrl + C) · B3: Paste (Ctrl + V) · B4: Switch App (Alt + Tab) · B5: Redo (Ctrl + Y) · B6: Save (Ctrl + S)",
            [Key("Z", ctrl: true), Key("C", ctrl: true), Key("V", ctrl: true), Key("Tab", alt: true), Key("Y", ctrl: true), Key("S", ctrl: true)]),
        new("tab-browser", "general", "Browser Navigation",
            "B1: Back (Alt + Left) · B2: Forward (Alt + Right) · B3: Close Tab (Ctrl + W) · B4: Next Tab (Ctrl + Tab) · B5: Scroll Up (1×) · B6: Scroll Down (1×)",
            [Key("Left", alt: true), Key("Right", alt: true), Key("W", ctrl: true), Key("Tab", ctrl: true), Scroll("Up"), Scroll("Down")]),
        new("tab-browser-tabs", "general", "Tabs & Search",
            "B1: New Tab (Ctrl + T) · B2: Close Tab (Ctrl + W) · B3: Reopen Tab (Ctrl + Shift + T) · B4: Find (Ctrl + F) · B5: Back (Alt + Left) · B6: Refresh (Ctrl + R)",
            [Key("T", ctrl: true), Key("W", ctrl: true), Key("T", ctrl: true, shift: true), Key("F", ctrl: true), Key("Left", alt: true), Key("R", ctrl: true)]),
        new("tab-scroll-mouse", "general", "Scroll & Click",
            "B1: Scroll Up (1×) · B2: Scroll Down (1×) · B3: Right Click · B4: Middle Click · B5: Mouse Back · B6: Mouse Forward",
            [Scroll("Up"), Scroll("Down"), Mouse("Right"), Mouse("Middle"), Mouse("Backward"), Mouse("Forward")]),
        new("tab-system", "general", "Reader & Docs",
            "B1: Enter · B2: Escape · B3: Page Up · B4: Page Down · B5: Tab · B6: Space",
            [Key("Enter"), Key("Escape"), Key("PageUp"), Key("PageDown"), Key("Tab"), Key("Space")]),
    ];

    public static IReadOnlyList<PenButtonPreset> PenPresets { get; } =
    [
        // Krita
        new("pen-krita-erase-color", "krita", "Erase + Color Selector",
            "B1: Eraser (E) · B2: Show Color Selector (Shift + I) · B3: Pan (Space).",
            [PenPresetSlot.Key("E"), PenPresetSlot.Key("I", shift: true), PenPresetSlot.Key("Space")]),
        new("pen-krita-erase-hold", "krita", "Erase + Hold Picker",
            "B1: Eraser (E) · B2: Hold Color Picker (Ctrl) · B3: Pan (Space).",
            [PenPresetSlot.Key("E"), PenPresetSlot.CtrlHold(), PenPresetSlot.Key("Space")]),
        new("pen-krita-erase-palette", "krita", "Erase + Pop-up Palette",
            "B1: Eraser (E) · B2: Right Click (Krita Pop-up Palette & Color Wheel) · B3: Pan (Space).",
            [PenPresetSlot.Key("E"), PenPresetSlot.Mouse("Right"), PenPresetSlot.Key("Space")]),
        new("pen-krita-erase-undo", "krita", "Erase + Undo",
            "B1: Eraser (E) · B2: Undo (Ctrl + Z) · B3: Pan (Space).",
            [PenPresetSlot.Key("E"), PenPresetSlot.Key("Z", ctrl: true), PenPresetSlot.Key("Space")]),
        new("pen-krita-picker-undo", "krita", "Color Picker + Undo",
            "B1: Color Picker (P) · B2: Undo (Ctrl + Z) · B3: Show Color Selector (Shift + I).",
            [PenPresetSlot.Key("P"), PenPresetSlot.Key("Z", ctrl: true), PenPresetSlot.Key("I", shift: true)]),
        new("pen-krita-mirror-undo", "krita", "Mirror + Undo",
            "B1: Mirror Canvas View (M) · B2: Undo (Ctrl + Z) · B3: Freehand Brush (B).",
            [PenPresetSlot.Key("M"), PenPresetSlot.Key("Z", ctrl: true), PenPresetSlot.Key("B")]),

        // Photoshop
        new("pen-ps-erase-picker", "photoshop", "Erase + Eyedropper",
            "B1: Eraser (E) · B2: Hold Eyedropper (Alt) · B3: Pan (Space).",
            [PenPresetSlot.Key("E"), PenPresetSlot.AltHold(), PenPresetSlot.Key("Space")]),
        new("pen-ps-erase-tool", "photoshop", "Erase + Eyedropper Tool",
            "B1: Eraser (E) · B2: Eyedropper Tool (I) · B3: Undo (Ctrl + Z).",
            [PenPresetSlot.Key("E"), PenPresetSlot.Key("I"), PenPresetSlot.Key("Z", ctrl: true)]),
        new("pen-ps-erase-undo", "photoshop", "Erase + Undo",
            "B1: Eraser (E) · B2: Undo (Ctrl + Z) · B3: Hold Eyedropper (Alt).",
            [PenPresetSlot.Key("E"), PenPresetSlot.Key("Z", ctrl: true), PenPresetSlot.AltHold()]),
        new("pen-ps-menu-pan", "photoshop", "Menu + Pan",
            "B1: Right Click (Context Menu) · B2: Pan (Space) · B3: Eraser (E).",
            [PenPresetSlot.Mouse("Right"), PenPresetSlot.Key("Space"), PenPresetSlot.Key("E")]),
        new("pen-ps-retouch", "photoshop", "Picker + Swap Color",
            "B1: Hold Eyedropper (Alt) · B2: Swap FG/BG Colors (X) · B3: Deselect (Ctrl + D).",
            [PenPresetSlot.AltHold(), PenPresetSlot.Key("X"), PenPresetSlot.Key("D", ctrl: true)]),

        // Clip Studio Paint
        new("pen-csp-erase-picker", "csp", "Erase + Eyedropper",
            "B1: Eraser (E) · B2: Hold Eyedropper (Alt) · B3: Pan (Space).",
            [PenPresetSlot.Key("E"), PenPresetSlot.AltHold(), PenPresetSlot.Key("Space")]),
        new("pen-csp-trans-picker", "csp", "Transparent + Eyedropper",
            "B1: Transparent Eraser (C) · B2: Eyedropper Tool (I) · B3: Undo (Ctrl + Z).",
            [PenPresetSlot.Key("C"), PenPresetSlot.Key("I"), PenPresetSlot.Key("Z", ctrl: true)]),
        new("pen-csp-erase-undo", "csp", "Erase + Undo",
            "B1: Eraser (E) · B2: Undo (Ctrl + Z) · B3: Redo (Ctrl + Y).",
            [PenPresetSlot.Key("E"), PenPresetSlot.Key("Z", ctrl: true), PenPresetSlot.Key("Y", ctrl: true)]),
        new("pen-csp-swap-undo", "csp", "Swap Color + Undo",
            "B1: Swap Main/Sub Color (X) · B2: Undo (Ctrl + Z) · B3: Pan (Space).",
            [PenPresetSlot.Key("X"), PenPresetSlot.Key("Z", ctrl: true), PenPresetSlot.Key("Space")]),
        new("pen-csp-menu-picker", "csp", "Menu + Eyedropper",
            "B1: Right Click (Context Menu) · B2: Hold Eyedropper (Alt) · B3: Pan (Space).",
            [PenPresetSlot.Mouse("Right"), PenPresetSlot.AltHold(), PenPresetSlot.Key("Space")]),

        // Blender
        new("pen-blender-color-undo", "blender", "Sample Color + Undo",
            "B1: Sample Color (Shift + X) · B2: Undo (Ctrl + Z) · B3: Brush Radius (F).",
            [PenPresetSlot.Key("X", shift: true), PenPresetSlot.Key("Z", ctrl: true), PenPresetSlot.Key("F")]),
        new("pen-blender-radius-color", "blender", "Brush Radius + Sample Color",
            "B1: Brush Radius (F) · B2: Sample Color (Shift + X) · B3: Undo (Ctrl + Z).",
            [PenPresetSlot.Key("F"), PenPresetSlot.Key("X", shift: true), PenPresetSlot.Key("Z", ctrl: true)]),
        new("pen-blender-sculpt", "blender", "Smooth + Invert Sculpt",
            "B1: Hold Smooth Brush (Shift) · B2: Hold Invert Brush (Ctrl) · B3: Brush Radius (F).",
            [PenPresetSlot.ShiftHold(), PenPresetSlot.CtrlHold(), PenPresetSlot.Key("F")]),
        new("pen-blender-strength", "blender", "Radius + Strength",
            "B1: Brush Radius (F) · B2: Brush Strength (Shift + F) · B3: Undo (Ctrl + Z).",
            [PenPresetSlot.Key("F"), PenPresetSlot.Key("F", shift: true), PenPresetSlot.Key("Z", ctrl: true)]),
        new("pen-blender-menu-undo", "blender", "Menu + Undo",
            "B1: Right Click (Context Menu) · B2: Undo (Ctrl + Z) · B3: Sample Color (Shift + X).",
            [PenPresetSlot.Mouse("Right"), PenPresetSlot.Key("Z", ctrl: true), PenPresetSlot.Key("X", shift: true)]),

        // GIMP
        new("pen-gimp-erase-picker", "gimp", "Erase + Color Picker",
            "B1: Eraser (Shift + E) · B2: Color Picker (O) · B3: Pan (Space).",
            [PenPresetSlot.Key("E", shift: true), PenPresetSlot.Key("O"), PenPresetSlot.Key("Space")]),
        new("pen-gimp-erase-undo", "gimp", "Erase + Undo",
            "B1: Eraser (Shift + E) · B2: Undo (Ctrl + Z) · B3: Pan (Space).",
            [PenPresetSlot.Key("E", shift: true), PenPresetSlot.Key("Z", ctrl: true), PenPresetSlot.Key("Space")]),
        new("pen-gimp-swap-undo", "gimp", "Swap Color + Undo",
            "B1: Swap Colors (X) · B2: Undo (Ctrl + Z) · B3: Eraser (Shift + E).",
            [PenPresetSlot.Key("X"), PenPresetSlot.Key("Z", ctrl: true), PenPresetSlot.Key("E", shift: true)]),
        new("pen-gimp-default-undo", "gimp", "Menu + Undo",
            "B1: Right Click (Context Menu) · B2: Undo (Ctrl + Z) · B3: Pan (Space).",
            [PenPresetSlot.Mouse("Right"), PenPresetSlot.Key("Z", ctrl: true), PenPresetSlot.Key("Space")]),

        // Aseprite
        new("pen-ase-erase-picker", "aseprite", "Erase + Eyedropper",
            "B1: Eraser (E) · B2: Hold Eyedropper (Alt) · B3: Pan (Space).",
            [PenPresetSlot.Key("E"), PenPresetSlot.AltHold(), PenPresetSlot.Key("Space")]),
        new("pen-ase-pencil-erase", "aseprite", "Pencil + Erase",
            "B1: Pencil Tool (B) · B2: Eraser (E) · B3: Undo (Ctrl + Z).",
            [PenPresetSlot.Key("B"), PenPresetSlot.Key("E"), PenPresetSlot.Key("Z", ctrl: true)]),
        new("pen-ase-frames", "aseprite", "Frame Step + Undo",
            "B1: Next Frame (.) · B2: Previous Frame (,) · B3: Undo (Ctrl + Z).",
            [PenPresetSlot.Key("Period"), PenPresetSlot.Key("Comma"), PenPresetSlot.Key("Z", ctrl: true)]),
        new("pen-ase-picker-undo", "aseprite", "Eyedropper + Undo",
            "B1: Eyedropper (I) · B2: Undo (Ctrl + Z) · B3: Eraser (E).",
            [PenPresetSlot.Key("I"), PenPresetSlot.Key("Z", ctrl: true), PenPresetSlot.Key("E")]),

        // Figma
        new("pen-figma-picker-undo", "figma", "Eyedropper + Undo",
            "B1: Eyedropper (I) · B2: Undo (Ctrl + Z) · B3: Pan (Space).",
            [PenPresetSlot.Key("I"), PenPresetSlot.Key("Z", ctrl: true), PenPresetSlot.Key("Space")]),
        new("pen-figma-move-pen", "figma", "Move + Pen",
            "B1: Move Tool (V) · B2: Pen Tool (P) · B3: Undo (Ctrl + Z).",
            [PenPresetSlot.Key("V"), PenPresetSlot.Key("P"), PenPresetSlot.Key("Z", ctrl: true)]),
        new("pen-figma-default-pan", "figma", "Menu + Pan",
            "B1: Right Click (Context Menu) · B2: Pan (Space) · B3: Undo (Ctrl + Z).",
            [PenPresetSlot.Mouse("Right"), PenPresetSlot.Key("Space"), PenPresetSlot.Key("Z", ctrl: true)]),
        new("pen-figma-copy-paste", "figma", "Copy + Paste",
            "B1: Copy (Ctrl + C) · B2: Paste (Ctrl + V) · B3: Undo (Ctrl + Z).",
            [PenPresetSlot.Key("C", ctrl: true), PenPresetSlot.Key("V", ctrl: true), PenPresetSlot.Key("Z", ctrl: true)]),

        // General / Browser / Windows Ink Native
        new("pen-native", "general", "Native Default",
            "Windows Ink Barrel Switch (or Right / Middle Click in Mouse Press Mode) on all pen buttons.",
            [PenPresetSlot.Default(), PenPresetSlot.Default(), PenPresetSlot.Default()]),
        new("pen-browser", "general", "Browser Back",
            "B1: Right Click (Context Menu) · B2: Back (Alt + Left) · B3: Copy (Ctrl + C).",
            [PenPresetSlot.Mouse("Right"), PenPresetSlot.Key("Left", alt: true), PenPresetSlot.Key("C", ctrl: true)]),
        new("pen-desktop", "general", "Copy & Paste",
            "B1: Copy (Ctrl + C) · B2: Paste (Ctrl + V) · B3: Undo (Ctrl + Z).",
            [PenPresetSlot.Key("C", ctrl: true), PenPresetSlot.Key("V", ctrl: true), PenPresetSlot.Key("Z", ctrl: true)]),
        new("pen-history", "general", "Undo & Redo",
            "B1: Undo (Ctrl + Z) · B2: Redo (Ctrl + Y) · B3: Enter.",
            [PenPresetSlot.Key("Z", ctrl: true), PenPresetSlot.Key("Y", ctrl: true), PenPresetSlot.Key("Enter")]),
        new("pen-tabs", "general", "New + Close Tab",
            "B1: Right Click (Context Menu) · B2: New Tab (Ctrl + T) · B3: Close Tab (Ctrl + W).",
            [PenPresetSlot.Mouse("Right"), PenPresetSlot.Key("T", ctrl: true), PenPresetSlot.Key("W", ctrl: true)]),
    ];

    public static string DescribeForButtonCount(string description, int maxSlots, int buttonCount, bool reversed = false)
    {
        if (string.IsNullOrEmpty(description) || buttonCount <= 0)
            return description;

        var parts = description.Split(" · ");
        if (parts.Length <= 1)
            return description;

        int limit = Math.Clamp(Math.Min(buttonCount, maxSlots), 1, parts.Length);
        var slice = parts.Take(limit).ToArray();
        if (!reversed)
            return string.Join(" · ", slice);

        var bodies = slice.Select(p =>
        {
            int colon = p.IndexOf(": ", StringComparison.Ordinal);
            return colon > 0 && p[0] == 'B' && int.TryParse(p[1..colon], out _)
                ? p[(colon + 2)..]
                : p;
        }).Reverse().ToArray();
        return string.Join(" · ", bodies.Select((body, idx) => $"B{idx + 1}: {body}"));
    }

    public static string DescribeTabletPreset(TabletButtonPreset preset, int buttonCount, bool reversed = false) =>
        DescribeForButtonCount(preset.Description, preset.Buttons.Count, buttonCount, reversed);

    public static string DescribePenPreset(PenButtonPreset preset, int buttonCount, bool reversed = false) =>
        DescribeForButtonCount(preset.Description, preset.Slots.Count, buttonCount, reversed);

    /// <summary>Compact shortcut strip shown on Tablet › Buttons preset cards, trimmed to <paramref name="buttonCount"/>.</summary>
    public static string SummarizeTabletPreset(TabletButtonPreset preset, int buttonCount, bool reversed = false)
    {
        if (preset.Buttons.Count == 0) return string.Empty;
        int limit = buttonCount > 0 ? Math.Min(buttonCount, preset.Buttons.Count) : preset.Buttons.Count;
        var items = preset.Buttons.Take(limit).Select(FormatCompactBinding);
        if (reversed) items = items.Reverse();
        return string.Join(" · ", items);
    }

    /// <summary>Compact shortcut strip shown on Pen › Buttons preset cards, trimmed to <paramref name="buttonCount"/>.</summary>
    public static string SummarizePenPreset(PenButtonPreset preset, int buttonCount, bool reversed = false)
    {
        if (preset.Slots.Count == 0) return string.Empty;
        int limit = buttonCount > 0 ? Math.Min(buttonCount, preset.Slots.Count) : preset.Slots.Count;
        var items = preset.Slots.Take(limit).Select(slot =>
            slot.UseDefaultAction ? "Default" : FormatCompactBinding(slot.Shortcut!));
        if (reversed) items = items.Reverse();
        return string.Join(" · ", items.Select((text, idx) => $"B{idx + 1}: {text}"));
    }

    internal static string FormatCompactBinding(AuxBinding binding) => binding.Kind switch
    {
        AuxKind.Mouse => binding.MouseButton switch
        {
            "Left" => "LMB",
            "Right" => "RMB",
            "Middle" => "MMB",
            "Backward" => "Back",
            "Forward" => "Fwd",
            _ => binding.MouseButton,
        },
        AuxKind.Scroll => binding.Scroll switch
        {
            "Up" => "Scr ↑",
            "Down" => "Scr ↓",
            "Left" => "Scr ←",
            "Right" => "Scr →",
            _ => $"Scr {binding.Scroll}",
        },
        AuxKind.Keyboard => FormatCompactCombo(binding.Combo),
        _ => "Unbound",
    };

    private static string FormatCompactCombo(AuxCombo combo)
    {
        var parts = new List<string>(4);
        if (combo.Ctrl) parts.Add("Ctrl");
        if (combo.Shift) parts.Add("Shift");
        if (combo.Alt) parts.Add("Alt");
        if (!string.IsNullOrEmpty(combo.Key) && !string.Equals(combo.Key, AuxKeyBinding.None, StringComparison.Ordinal))
            parts.Add(FormatCompactKey(combo.Key));
        return parts.Count > 0 ? string.Join("+", parts) : "Unbound";
    }

    private static string FormatCompactKey(string key) => key switch
    {
        "LeftBracket" => "[",
        "RightBracket" => "]",
        "Minus" => "-",
        "Equal" => "=",
        "Comma" => ",",
        "Period" => ".",
        "Backslash" => "\\",
        "Escape" => "Esc",
        "Delete" => "Del",
        "Insert" => "Ins",
        "PageUp" => "PgUp",
        "PageDown" => "PgDn",
        "Add" => "Num+",
        "Subtract" => "Num-",
        _ when key.Length == 2 && key[0] == 'D' && char.IsDigit(key[1]) => key[1].ToString(),
        _ when key.StartsWith("Keypad", StringComparison.Ordinal) && key.Length == 7 && char.IsDigit(key[6]) => $"Num{key[6]}",
        _ => key,
    };

    public static ButtonPresetOrder MatchTabletPreset(IReadOnlyList<AuxBinding?> current, TabletButtonPreset preset)
    {
        int count = Math.Min(current.Count, preset.Buttons.Count);
        if (count == 0) return ButtonPresetOrder.None;
        if (MatchesTabletPresetOrder(current, preset, count, reversed: false))
            return ButtonPresetOrder.Forward;
        if (MatchesTabletPresetOrder(current, preset, count, reversed: true))
            return ButtonPresetOrder.Reversed;
        return ButtonPresetOrder.None;
    }

    public static bool MatchesTabletPreset(IReadOnlyList<AuxBinding?> current, TabletButtonPreset preset) =>
        MatchTabletPreset(current, preset) != ButtonPresetOrder.None;

    private static bool MatchesTabletPresetOrder(IReadOnlyList<AuxBinding?> current, TabletButtonPreset preset, int count, bool reversed)
    {
        for (int i = 0; i < count; i++)
        {
            int presetIndex = reversed ? count - 1 - i : i;
            if (current[i] is not { } actual || !AppScrollPresets.Matches(actual, preset.Buttons[presetIndex]))
                return false;
        }
        return true;
    }

    public static string? DetectTabletAppKey(IReadOnlyList<AuxBinding?> current) =>
        TabletPresets.FirstOrDefault(p => MatchesTabletPreset(current, p))?.AppKey;

    public static PluginSettingStore? BuildPenSlotStore(PenPresetSlot slot, int buttonIndex) =>
        slot.UseDefaultAction
            ? PenButtonBinding.MakeDefault(buttonIndex)
            : AuxKeyBinding.MakeBinding(slot.Shortcut!);

    public static string? DetectPenAppKey(IReadOnlyList<PluginSettingStore?> stores) =>
        PenPresets.FirstOrDefault(p => MatchesPenPreset(stores, p))?.AppKey;

    public static ButtonPresetOrder MatchPenPreset(IReadOnlyList<PluginSettingStore?> stores, PenButtonPreset preset)
    {
        int count = Math.Min(stores.Count, preset.Slots.Count);
        if (count == 0) return ButtonPresetOrder.None;
        if (MatchesPenPresetOrder(stores, preset, count, reversed: false))
            return ButtonPresetOrder.Forward;
        if (MatchesPenPresetOrder(stores, preset, count, reversed: true))
            return ButtonPresetOrder.Reversed;
        return ButtonPresetOrder.None;
    }

    public static bool MatchesPenPreset(IReadOnlyList<PluginSettingStore?> stores, PenButtonPreset preset) =>
        MatchPenPreset(stores, preset) != ButtonPresetOrder.None;

    private static bool MatchesPenPresetOrder(IReadOnlyList<PluginSettingStore?> stores, PenButtonPreset preset, int count, bool reversed)
    {
        for (int i = 0; i < count; i++)
        {
            int presetIndex = reversed ? count - 1 - i : i;
            var store = stores[i];
            var slot = preset.Slots[presetIndex];
            if (slot.UseDefaultAction)
            {
                if (PenSwitchBinding.DetectMode(store, PenSwitchKind.PenButton, i + 1) != PenSwitchBindingMode.Auto)
                    return false;
            }
            else
            {
                var actual = AuxKeyBinding.ReadBinding(store);
                if (actual == null || !AppScrollPresets.Matches(actual, slot.Shortcut!))
                    return false;
            }
        }
        return true;
    }
}
