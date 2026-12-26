using System.Buffers.Binary;

namespace Unity;

/// <summary>Textures the mount makes from the game's, for spot lights, turned probes and grading, kept while it's mounted.</summary>
partial class GameMount
{
	readonly Dictionary<(ObjectRef Cookie, ObjectRef Ies, float Outer, float Inner), Texture> spotCookies = [];
	readonly Dictionary<(ObjectRef Texture, Rotation Turn), Texture> turnedProbes = [];
	readonly Dictionary<string, Texture> gradingLookups = [];

	/// <summary>A high definition spot's cookie, or white, times its smooth cone, squared, as ours fade by cookie. Half angles.</summary>
	internal Texture SpotCookie( ObjectRef cookie, ObjectRef ies, float outer, float inner )
	{
		var key = (cookie, ies, outer, inner);
		if ( spotCookies.TryGetValue( key, out var made ) ) return made;

		Color32[] pixels = null;
		int width = 0, height = 0;
		bool srgb = false;
		if ( !cookie.IsNull && LoadTexture( cookie ) is { } source )
		{
			try { (pixels, width, height, srgb) = (source.GetPixels( 0 ), source.Width, source.Height, new TextureData( Data, cookie ).IsSrgb); }
			catch ( Exception e ) { Log.Warning( $"Couldn't read light cookie {cookie.Name}: {e.Message}" ); }
		}
		// An IES profile is a linear half float image over the same square, peaking on the axis.
		TextureData profile = null;
		if ( !ies.IsNull )
		{
			try { profile = new TextureData( Data, ies ); }
			catch ( Exception e ) { Log.Warning( $"Couldn't read IES profile {ies.Name}: {e.Message}" ); }
			if ( profile?.Format != ImageFormat.RGBA16161616F ) profile = null;
		}
		int size = pixels is null && profile is null ? 64 : Math.Clamp( Math.Max( Math.Max( width, height ), profile is null ? 0 : profile.Width * 2 ), 64, 256 );

		float cosOuter = MathF.Cos( outer.DegreeToRadian() ), tanOuter = MathF.Tan( outer.DegreeToRadian() );
		float scale = 1 / MathF.Max( MathF.Cos( inner.DegreeToRadian() ) - cosOuter, 0.0001f );
		var bytes = new byte[size * size * 8];
		for ( int row = 0; row < size; row++ )
			for ( int column = 0; column < size; column++ )
			{
				// Ours spans the cone's tangent left to right and top to bottom, and Unity's right to left and bottom to top.
				float u = (column + 0.5f) / size, v = (row + 0.5f) / size;
				float left = (u - 0.5f) * 2 * tanOuter, up = (0.5f - v) * 2 * tanOuter;
				float cone = Math.Clamp( (1 / MathF.Sqrt( 1 + left * left + up * up ) - cosOuter) * scale, 0, 1 );
				var light = new Vector3( cone * cone );
				if ( pixels is not null )
				{
					// Unity's rows go up from the bottom one, which comes first.
					var sample = pixels[Math.Min( (int)((1 - v) * height), height - 1 ) * width + Math.Min( (int)((1 - u) * width), width - 1 )];
					var color = new Color( sample.r / 255f, sample.g / 255f, sample.b / 255f );
					if ( srgb ) color = color.ToLinear();
					light *= new Vector3( color.r, color.g, color.b );
				}
				if ( profile is not null ) light *= Profile( profile, 1 - u, 1 - v );
				var texel = bytes.AsSpan( (row * size + column) * 8 );
				BinaryPrimitives.WriteHalfLittleEndian( texel, (Half)light.x );
				BinaryPrimitives.WriteHalfLittleEndian( texel[2..], (Half)light.y );
				BinaryPrimitives.WriteHalfLittleEndian( texel[4..], (Half)light.z );
				BinaryPrimitives.WriteHalfLittleEndian( texel[6..], (Half)1 );
			}

		var texture = Texture.Create( size, size, ImageFormat.RGBA16161616F ).WithName( $"spot cookie {(pixels is null ? "none" : cookie.Name)}{(profile is null ? "" : $" ies {ies.Name}")} {outer:0.#} {inner:0.#}" )
			.WithData( bytes ).Finish();
		spotCookies[key] = texture;
		return texture;
	}

	/// <summary>An IES profile's strength at a point of its square, u right and v up from its first row, between texel centres.</summary>
	static Vector3 Profile( TextureData profile, float u, float v )
	{
		float x = Math.Clamp( u * profile.Width - 0.5f, 0, profile.Width - 1 ), y = Math.Clamp( v * profile.Height - 0.5f, 0, profile.Height - 1 );
		int x0 = (int)x, y0 = (int)y, x1 = Math.Min( x0 + 1, profile.Width - 1 ), y1 = Math.Min( y0 + 1, profile.Height - 1 );
		Vector3 At( int px, int py )
		{
			var texel = profile.Pixels.AsSpan( (py * profile.Width + px) * 8 );
			return new( (float)BinaryPrimitives.ReadHalfLittleEndian( texel ), (float)BinaryPrimitives.ReadHalfLittleEndian( texel[2..] ), (float)BinaryPrimitives.ReadHalfLittleEndian( texel[4..] ) );
		}
		float fx = x - x0, fy = y - y0;
		return Vector3.Lerp( Vector3.Lerp( At( x0, y0 ), At( x1, y0 ), fx ), Vector3.Lerp( At( x0, y1 ), At( x1, y1 ), fx ), fy );
	}

	/// <summary>A probe's cube map turned by <paramref name="turn"/> in the cube's own axes, or null if it can't be.</summary>
	internal Texture TurnedProbe( ObjectRef texture, Rotation turn )
	{
		var key = (texture, turn);
		if ( turnedProbes.TryGetValue( key, out var made ) ) return made;
		Texture result = null;
		try
		{
			var data = new TextureData( Data, texture );
			if ( data.Mips == 1 && CubeFilter.Filter( data, out int mips, new System.Numerics.Quaternion( turn.x, turn.y, turn.z, turn.w ) ) is { } filtered )
				result = Texture.CreateCube( data.Width, data.Height, data.Format ).WithName( $"{texture.Name} turned" ).WithMips( mips ).WithStaticUsage().WithData( filtered ).Finish();
		}
		catch ( Exception e ) { Log.Warning( $"Couldn't turn probe {texture.Name}: {e.Message}" ); }
		return turnedProbes[key] = result;
	}

	/// <summary>A map's grading lookup, kept here: a reopened scene finds it by name, and once collected the grade turns black.</summary>
	internal Texture GradingLookup( string map ) =>
		Grading( map ) is { } grading ? gradingLookups.TryGetValue( map, out var made ) ? made : gradingLookups[map] = grading.Lookup( $"grading {map}" ) : null;
}
