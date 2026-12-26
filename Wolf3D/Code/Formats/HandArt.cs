using System;
using System.Collections.Generic;

namespace Wolf3D;

// cl_wolf3d_weapon_profiles.ShadeWeaponSideProfile and weaponMountProfiles.
internal readonly record struct HandArt( int Size, int GripX, int GripY, int MuzzleX, int MuzzleY, int Crop, int Pitch, int Depth )
{
	internal static HandArt Profile( int tier ) => tier switch
	{
		0 => new( 14, 46, 35, 10, 33, 0, -90, 2 ),
		1 => new( 14, 43, 38, 12, 30, 0, 0, 2 ),
		2 => new( 29, 47, 54, 12, 49, 3, -15, 2 ),
		_ => new( 26, 51, 55, 6, 49, 4, -15, 4 )
	};
	internal static byte[] Pixels( int tier, VSwap swap, WolfGraphics gfx )
	{
		var input = new byte[64 * 64 * 4];
		swap.WriteRgba( swap.SpriteStart + (tier < 2 ? (gfx.Spear ? 401 : 416) + tier * 5 : 27 + tier), input );
		if ( tier >= 2 ) return input;
		bool knife = tier == 0;
		var mask = gfx.Picture( 91 + tier ).Pixels;
		var gray = new List<int>();
		var blue = new List<int>();
		for ( int i = 0; i < input.Length; i += 4 )
		{
			if ( input[i + 3] == 0 ) continue;
			int r = input[i], g = input[i + 1], b = input[i + 2];
			var ramp = r == g && g == b ? gray : !knife && b > 1.4 * r && b > 1.4 * g ? blue : null;
			if ( ramp == null ) continue;
			int color = r << 16 | g << 8 | b;
			if ( !ramp.Contains( color ) ) ramp.Add( color );
		}
		static double Light( int c ) => (c >> 16) * 0.299 + ((c >> 8) & 255) * 0.587 + (c & 255) * 0.114;
		gray.Sort();
		blue.Sort( ( a, b ) => Light( a ).CompareTo( Light( b ) ) );
		var metal = blue.Count > 0 ? blue : gray;
		if ( gray.Count == 0 ) gray = metal;
		var pixels = new byte[input.Length];
		bool Solid( int x, int y ) => (uint)x < 48 && (uint)y < 24 && mask[y * 48 + x] == 0;
		for ( int y = 0; y < 24; y++ )
			for ( int x = 0; x < 48; x++ )
			{
				if ( !Solid( x, y ) ) continue;
				bool handle = knife ? x > 31 : x >= 30 && y >= 14;
				bool edge = !Solid( x - 1, y ) || !Solid( x + 1, y ) || !Solid( x, y - 1 ) || !Solid( x, y + 1 );
				double level = handle ? (edge ? 0 : y % 3 == 0 ? 0.32 : 0.16)
					: knife ? (!Solid( x, y + 1 ) ? 1 : edge ? 0.25 : y <= 12 ? 0.85 : 0.6)
					: edge ? 0.08 : y <= 9 ? 0.9 : y <= 11 ? 0.7 : 0.4;
				var ramp = handle ? gray : metal;
				int c = ramp[(int)(level * (ramp.Count - 1) + 0.5)], i = ((y + 20) * 64 + x + 8) * 4;
				pixels[i] = (byte)(c >> 16); pixels[i + 1] = (byte)(c >> 8); pixels[i + 2] = (byte)c; pixels[i + 3] = 255;
			}
		return pixels;
	}
}
