using UnityEngine;

public static class UITheme
{
    #region 1. Core Brand Palette

    public static readonly Color DeepSpaceBlue = Hex(0x003049);
    public static readonly Color FlagRed = Hex(0xD62828);
    public static readonly Color PrincetonOrange = Hex(0xF77F00);
    public static readonly Color SunflowerGold = Hex(0xFCBF49);
    public static readonly Color VanillaCustard = Hex(0xEAE2B7);

    // Rich-text hex strings για TMP tags (<color=...>)
    public const string HexGold = "#FCBF49";
    public const string HexRed = "#D62828";
    public const string HexOrange = "#F77F00";

    #endregion

    #region 2. Surfaces, Modals & HUD

    public static readonly Color ModalBg = Hex(0x00263B, 0.96f);
    public static readonly Color ModalBorder = Hex(0x164C6B, 0.90f);
    public static readonly Color HudPillBg = Hex(0x002438, 0.88f);
    public static readonly Color SurfaceLight = Hex(0x0A425E, 0.88f);
    public static readonly Color Divider = Hex(0x9AB4C2, 0.25f);
    public static readonly Color VignetteTint = Hex(0x001522, 1.00f);

    #endregion

    #region 3. Catalogue Cards & Selection States

    public static readonly Color CardBgNormal = Hex(0xF7F3DE, 1.00f);
    public static readonly Color CardBgSelected = Hex(0x003854, 1.00f);
    public static readonly Color CardBorderNormal = Hex(0x0E3D57, 0.65f);
    public static readonly Color CardTextNormal = DeepSpaceBlue;
    public static readonly Color CardTextSelected = Hex(0xF5F7FA, 1.00f);

    public static readonly Color SelEmptyBg = SurfaceLight;
    public static readonly Color SelMaxBg = FlagRed;

    #endregion

    #region 4. Typography & Status

    public static readonly Color TextPrimary = Hex(0xF5F7FA, 1.00f);
    public static readonly Color TextMuted = Hex(0x9AB4C2, 1.00f);
    public static readonly Color TextOnAccent = DeepSpaceBlue;
    public static readonly Color StatusWarning = SunflowerGold;

    #endregion

    #region 5. Helpers

    public static Color Hex(uint rgb, float alpha = 1f)
    {
        float r = ((rgb >> 16) & 0xFF) / 255f;
        float g = ((rgb >> 8) & 0xFF) / 255f;
        float b = (rgb & 0xFF) / 255f;
        return new Color(r, g, b, alpha);
    }

    #endregion
}