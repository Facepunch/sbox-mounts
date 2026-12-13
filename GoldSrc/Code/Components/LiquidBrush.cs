namespace GoldSrc.Maps;

[Hide]
public sealed class LiquidBrush : Component
{
	internal const string WaterTag = "goldsrc_water";

	[Property] public BBox ModelBounds { get; set; }
	[Property] public int Root { get; set; }

	internal static bool IsLiquid( int contents ) => contents is -3 or -4 or -5 or (<= -9 and >= -14);
}
