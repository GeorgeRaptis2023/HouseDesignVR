using UnityEngine;

public static class UITheme
{
    // --- Βασική Παλέτα ---
    public static readonly Color DeepSpaceBlue = Hex(0x003049);
    public static readonly Color FlagRed = Hex(0xD62828);
    public static readonly Color PrincetonOrange = Hex(0xF77F00);
    public static readonly Color SunflowerGold = Hex(0xFCBF49);
    public static readonly Color VanillaCustard = Hex(0xEAE2B7);

    // Hex strings για TextMeshPro rich text (<color=#...>)
    public const string HexGold = "#FCBF49";
    public const string HexOrange = "#F77F00";
    public const string HexRed = "#D62828";
    public const string HexVanilla = "#EAE2B7";

    // --- Επιφάνειες & Panels ---
    public static readonly Color ModalBg = Hex(0x00263B, 0.96f); // Ελαφρώς πιο βαθύ Deep Space Blue
    public static readonly Color ModalBorder = Hex(0x165170, 0.85f);
    public static readonly Color SurfaceLight = Hex(0x093D59, 1.00f); // Search bar & ανενεργά tabs
    public static readonly Color HudPillBg = Hex(0x00263B, 0.84f);
    public static readonly Color Divider = Hex(0xEAE2B7, 0.14f);

    // --- Κάρτες Επίπλων ---
    public static readonly Color CardBgNormal = Hex(0xF5F1DC, 1.00f); // Πολύ απαλό Vanilla για καθαρά λευκά thumbnails
    public static readonly Color CardBgSelected = Hex(0x063B57, 1.00f);
    public static readonly Color CardBorderNormal = Hex(0xEAE2B7, 0.35f);
    public static readonly Color CardTextNormal = DeepSpaceBlue;
    public static readonly Color CardTextSelected = VanillaCustard;

    // --- Κείμενα ---
    public static readonly Color TextPrimary = Hex(0xFAF7E8, 1.00f); // Θερμό λευκό-βανίλια
    public static readonly Color TextMuted = Hex(0x9AB4C2, 1.00f);
    public static readonly Color TextOnAccent = Hex(0x002033, 1.00f);

    // --- Selected Counter Progression (0/7 -> 7/7) ---
    public static readonly Color SelEmptyBg = Hex(0x093D59, 0.92f); // 0/7
    public static readonly Color SelLowBg = Hex(0xFCBF49, 0.28f); // 1-3/7 (Sunflower Gold tint)
    public static readonly Color SelHighBg = Hex(0xF77F00, 0.88f); // 4-6/7 (Princeton Orange)
    public static readonly Color SelMaxBg = FlagRed;              // 7/7 (Flag Red maxed-out)

    // --- Status & Vignette ---
    public static readonly Color StatusWarning = SunflowerGold;
    public static readonly Color StatusDanger = FlagRed;
    public static readonly Color VignetteTint = Hex(0x001826, 1.00f);

    public static Color Hex(int rgb, float alpha = 1f)
    {
        return new Color(
            ((rgb >> 16) & 0xFF) / 255f,
            ((rgb >> 8) & 0xFF) / 255f,
            (rgb & 0xFF) / 255f,
            alpha);
    }
}