using System;
using System.IO;

namespace Wolf3D;

internal enum Edition { Wolf, Spear }

internal static class Palette
{
	// gmWolf3d cl_wolf3d_vswap.lua, HARDCODED_GAMEPAL_B64.
	const string GamePal =
		"AAAAAACoAKgAAKioqAAAqACoqFQAqKioVFRUVFT8VPxUVPz8/FRU/FT8/PxU/Pz87Ozs3Nzc0NDQwMDAtLS0qKiomJiYjIyM" +
		"fHx8cHBwZGRkVFRUSEhIODg4LCwsICAg/AAA7AAA4AAA1AAAyAAAvAAAsAAApAAAmAAAiAAAfAAAcAAAZAAAWAAATAAAQAAA" +
		"/NjY/Li4/Jyc/Hx8/Fxc/EBA/CAg/AAA/Khc/JhA/Igg/HgA5GwAzGAAtFQAnEwA/PzY/Py4/Pyc/Px8/Phc/PRA/PQg/PQA" +
		"5NgAzMQAtKwAnJwAhIQAcGwAWFQAQEAA0PxcxPxAtPwgoPwAkOQAgMwAdLQAYJwA2PzYvPy4nPycgPx8YPxcQPxAIPwgAPwA" +
		"APwAAOwAAOAAANQABMgABLwABLAABKQABJgABIgABHwABHAABGQABFgABEwABEAA2Pz8uPz8nPz8fPz4XPz8QPz8IPz8APz8" +
		"AOTkAMzMALS0AJycAISEAHBwAFhYAEBAXLz8QLD8IKj8AJz8AIzkAHzMAGy0AFyc2Nj8uLz8nJz8fID8XGD8QED8ICT8AAT8" +
		"AAD8AADsAADgAADUAADIAAC8AACwAACkAACYAACIAAB8AABwAABkAABYAABMAABAKCgo/OA0/NQk/MwY/MAI/LQAtCD8qAD8" +
		"mADkgADMdAC0YACcUACERABwNABYKABA/Nj8/Lj8/Jz8/Hz8/Fz8/ED8/CD8/AD84ADkyADMtAC0nACchACEbABwWABYQABA" +
		"/Ojc/ODQ/NjE/NS8/Myw/MSk/Lyc/LiQ/LCA/KRw/Jxg8JRc6IxY3IhU0IBQyHxMvHhItHBEqGhAoGQ8nGA4kFw0iFgwgFAs" +
		"dEwobEgkXEAgVDwcSDgYQDAYOCwUKCAMYABkAGRkAGBgAAAcAAAsMCQQSABIUABQAAA0HBwcTExMXFxcQEBAMDAwNDQ02PT0" +
		"uOjonNzcdMjISMDAILS0ILCwAKSkAJiYAIyMAISEAHx8AHh4AHR0AHBwAGxsmACI";

	public static byte[] Load( Edition game, byte[] overrideRgb = null )
	{
		byte[] rgb;
		if ( overrideRgb is null ) rgb = Convert.FromBase64String( GamePal );
		else
		{
			if ( overrideRgb.Length < 768 ) throw new InvalidDataException( "Truncated GAMEPAL.PAL" );
			rgb = overrideRgb.AsSpan( 0, 768 ).ToArray();
		}

		if ( Array.TrueForAll( rgb, value => value <= 63 ) )
		{
			for ( int i = 0; i < rgb.Length; i++ ) rgb[i] = (byte)(rgb[i] << 2 | rgb[i] >> 4);
		}
		if ( game == Edition.Spear )
		{
			rgb.AsSpan( 166 * 3, 6 ).Clear();
			rgb[166 * 3 + 1] = 56;
			rgb[167 * 3 + 1] = 40;
		}
		return rgb;
	}
}
