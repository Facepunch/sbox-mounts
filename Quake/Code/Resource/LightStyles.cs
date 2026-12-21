namespace Quake;

internal sealed class LightStyles : ResourceLoader<GameMount>
{
	internal const string Asset = "lighting/styles.vtex";
	internal const string MountedPath = "mount://quake/" + Asset;

	internal static readonly string[] Patterns =
	[
		// 0 normal
		"m",
		// 1 FLICKER (first variety)
		"mmnmmommommnonmmonqnmmo",
		// 2 SLOW STRONG PULSE
		"abcdefghijklmnopqrstuvwxyzyxwvutsrqponmlkjihgfedcba",
		// 3 CANDLE (first variety)
		"mmmmmaaaaammmmmaaaaaabcdefgabcdefg",
		// 4 FAST STROBE
		"mamamamamama",
		// 5 GENTLE PULSE 1
		"jklmnopqrstuvwxyzyxwvutsrqponmlkj",
		// 6 FLICKER (second variety)
		"nmonqnmomnmomomno",
		// 7 CANDLE (second variety)
		"mmmaaaabcdefgmmmmaaaammmaamm",
		// 8 CANDLE (third variety)
		"mmmaaammmaaammmabcdefaaaammmmabcdefmmmaaaa",
		// 9 SLOW STROBE (fourth variety)
		"aaaaaaaazzzzzzzz",
		// 10 FLUORESCENT FLICKER
		"mmamammmmammamamaaamammma",
		// 11 SLOW PULSE NOT FADE TO BLACK
		"abcdefghijklmnopqrrqponmlkjihgfedcba",
	];

	protected override object Load()
	{
		const int width = 64;
		int height = (Patterns.Length + 3) / 4;
		var pixels = new byte[width * height * 4];
		for ( int i = 0; i < Patterns.Length; i++ )
		{
			var pattern = Patterns[i];
			int channel = i / 4 * width * 4 + i % 4;
			for ( int frame = 0; frame < pattern.Length; frame++ )
				pixels[channel + frame * 4] = (byte)pattern[frame];
			// The last column stores the pattern length in 10 Hz ticks.
			pixels[channel + (width - 1) * 4] = (byte)pattern.Length;
		}
		return Texture.Create( width, height, ImageFormat.RGBA8888 ).WithName( Path ).WithData( pixels ).Finish();
	}
}
