namespace Marathon.Game;

/// <summary>One of the planets in a map's sky.</summary>
/// <param name="Texture">The game's picture of its surface.</param>
/// <param name="At">Where the game's sky has it, in metres, and how large its radius is.</param>
/// <param name="Tint">The mount's own.</param>
/// <param name="Shown">How much of it comes through the cloud. The mount's own.</param>
internal sealed record SkyPlanet( uint Texture, Vector3 At, float Radius, Color Tint, float Shown );

/// <summary>
/// The sky of a map in the open, drawn by marathon_sky.shader. The game keeps its cloud noise, its planets and where they
/// stand in the packages, but fills in the colours while it runs. Those here are the mount's.
/// </summary>
/// <param name="Zenith">Overhead.</param>
/// <param name="Horizon">Low down.</param>
/// <param name="Glow">What the sun behind the cloud adds around itself.</param>
/// <param name="Cover">How much darker and lighter the clouds make it, 0 to 1.</param>
/// <param name="Disc">How bright the sun's own disc is, as a multiple of <paramref name="Glow"/>.</param>
internal sealed record MapSky( Color Zenith, Color Horizon, Color Glow, float Cover, float Disc, params SkyPlanet[] Planets )
{
	/// <summary>The noise the game's sky materials share.</summary>
	const uint Clouds = 0x80A5EC07;

	/// <summary>Null when the shader is missing.</summary>
	public Material Make( MarathonMount mount )
	{
		if ( Material.FromShader( "shaders/marathon_sky.shader" ) is not { } material ) return null;
		static Vector3 Of( Color c ) => new( c.r, c.g, c.b );
		material.Set( "g_tClouds", mount.LoadTexture( Clouds ) ?? Texture.White );
		material.Set( "g_vZenith", Of( Zenith ) );
		material.Set( "g_vHorizon", Of( Horizon ) );
		material.Set( "g_vGlow", Of( Glow ) );
		material.Set( "g_vCover", new Vector4( Cover, 1, Disc, 0 ) );
		for ( int i = 0; i < 2; i++ )
		{
			var planet = i < Planets.Length ? Planets[i] : null;
			material.Set( $"g_tPlanet{i}", (planet is null ? null : mount.LoadTexture( planet.Texture )) ?? Texture.White );
			material.Set( $"g_vPlanet{i}", planet is null ? new Vector4( 0, 0, 1, 0 ) : new Vector4( planet.At.Normal, MathF.Min( planet.Radius / planet.At.Length, 0.95f ) ) );
			material.Set( $"g_vTint{i}", planet is null ? Vector4.Zero : new Vector4( Of( planet.Tint ), planet.Shown ) );
		}
		return material;
	}
}
