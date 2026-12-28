using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Mounting;
using Prey.Formats;
using Prey.Textures;

namespace Prey;

/// <summary>
/// What coral is made of: golden filaments, lit from within by a glow that drifts along them, and sheets of the finest
/// ones with nothing between them. The filaments are solid, but for when they come and go.
/// </summary>
internal sealed class CoralMaterial( CoralMaterial.Kind kind ) : ResourceLoader<PreyGameMount>
{
	internal enum Kind { Sheets, Flesh, Fading }

	const string From = "Objects/Environment/Architecture/Coral/";
	const string StrandMap = From + "coral_neurons_a_diff.dds", Glow = From + "Coral_neurons_gradient_A_diff.dds";

	/// <summary>Whether the game has all of it.</summary>
	public static bool IsThere( PreyGameMount host ) => host.Files.Exists( StrandMap ) && host.Files.Exists( Glow );

	/// <summary>Reads the textures ahead. Any thread.</summary>
	public static bool Prepare( PreyGameMount host )
	{
		ReadStrands( host );
		ReadGlow( host );
		ReadVeins( host );
		return true;
	}

	static TextureData ReadStrands( PreyGameMount host ) => host.ReadTexture( StrandMap + "|strands", () => MakeStrands( host ) );
	static TextureData ReadGlow( PreyGameMount host ) => host.ReadTexture( Glow + "|gold", () => MakeGlow( host ) );

	static TextureData ReadVeins( PreyGameMount host ) => host.ReadTexture( Glow + "|veins", () => MakeVeins( host ) );

	/// <summary>From nothing through amber and gold to pale gold.</summary>
	static Vector3 Gold( float bright )
	{
		Vector3 dim = new( 0.3f, 0.12f, 0.025f ), gold = new( 1, 0.62f, 0.2f ), pale = new( 1, 0.9f, 0.62f );
		return bright < 0.16f ? dim * MathF.Max( bright / 0.16f, 0 )
			: bright < 0.45f ? Vector3.Lerp( dim, gold, (bright - 0.16f) / 0.29f )
			: Vector3.Lerp( gold, pale, MathF.Min( (bright - 0.45f) / 0.35f, 1 ) );
	}

	static float Bright( byte[] data, int at ) => (data[at] * 0.45f + data[at + 1] * 0.4f + data[at + 2] * 0.15f) / 255;

	static void Put( byte[] data, int at, Vector3 color )
	{
		for ( int c = 0; c < 3; c++ )
			data[at + c] = (byte)Math.Clamp( color[c] * 255 + 0.5f, 0, 255 );
		data[at + 3] = 255;
	}

	static TextureData Finish( string name, Pixels full )
	{
		var levels = new List<Pixels> { full };
		while ( levels[^1].Width > 1 || levels[^1].Height > 1 )
			levels.Add( levels[^1].Halved() );
		levels.Reverse();
		return new TextureData( name, ImageFormat.RGBA8888, full.Width, full.Height, levels.Count, levels.SelectMany( x => x.Data ).ToArray() );
	}

	/// <summary>The game's own pattern, in golds. As it is, much of it is red.</summary>
	static TextureData MakeGlow( PreyGameMount host )
	{
		if ( DdsFile.Read( host.Files.Read, Glow, 1024 ) is not { Format: DdsFile.Packing.Bc1 } file )
			return null;
		var full = Pixels.FromBc1( file.Mips[0] );
		for ( int at = 0; at < full.Data.Length; at += 4 )
			Put( full.Data, at, Gold( Bright( full.Data, at ) ) );
		return Finish( Glow + "|gold", full );
	}

	/// <summary>Bright fibres that run along dark ones, and come and go with the game's own pattern.</summary>
	static TextureData MakeVeins( PreyGameMount host )
	{
		if ( DdsFile.Read( host.Files.Read, Glow, 512 ) is not { Format: DdsFile.Packing.Bc1 } file )
			return null;
		var from = Pixels.FromBc1( file.Mips[0] );
		var full = new Pixels( 512, 128 );
		static float Fibre( float x, int sharp ) => MathF.Pow( 0.5f + 0.5f * MathF.Sin( x * MathF.Tau ), sharp );
		for ( int y = 0; y < full.Height; y++ )
		for ( int x = 0; x < full.Width; x++ )
		{
			float u = (x + 0.5f) / full.Width, v = (y + 0.5f) / full.Height, a = u * MathF.Tau;
			// The warm middle of the pattern, there and back again so that it has no seam
			int row = (int)((0.1f + 0.34f * (1 - MathF.Abs( v * 2 - 1 ))) * from.Height);
			float glow = Bright( from.Data, (row * from.Width + (int)(u * from.Width)) * 4 );
			float fibres = Fibre( 3 * v + 0.35f * MathF.Sin( a ) + 0.16f * MathF.Sin( a * 3 + 1 ), 3 ) + 0.7f * Fibre( 5 * v - 0.3f * MathF.Sin( a + 2 ) + 0.2f * MathF.Sin( a * 2 ), 5 );
			Put( full.Data, (y * full.Width + x) * 4, Gold( 0.09f + 0.42f * glow + fibres * (0.08f + 0.8f * glow) ) );
		}
		return Finish( Glow + "|veins", full );
	}

	/// <summary>The game's picture of them is white on black. Here the black is see-through, and so are the edges.</summary>
	static TextureData MakeStrands( PreyGameMount host )
	{
		if ( DdsFile.Read( host.Files.Read, StrandMap, 1024 ) is not { Format: DdsFile.Packing.Bc1 } file )
			return null;

		var levels = new List<Pixels> { Pixels.FromBc1( file.Mips[0] ) };
		var full = levels[0];
		for ( int y = 0; y < full.Height; y++ )
		{
			float v = (y + 0.5f) / full.Height, edge = Math.Clamp( MathF.Min( v, 1 - v ) / 0.16f, 0, 1 );
			edge = edge * edge * (3 - 2 * edge);
			for ( int x = 0; x < full.Width; x++ )
			{
				int at = (y * full.Width + x) * 4;
				float bright = (full.Data[at] + full.Data[at + 1] + full.Data[at + 2]) / 765f;
				// Most of it is a dark grey rather than black
				float there = Math.Clamp( (bright - 0.22f) / 0.34f, 0, 1 ) * edge;
				full.Data[at] = full.Data[at + 1] = full.Data[at + 2] = 255;
				full.Data[at + 3] = (byte)(there * 255 + 0.5f);
			}
		}
		while ( levels[^1].Width > 1 || levels[^1].Height > 1 )
			levels.Add( levels[^1].Halved() );
		// What's thin would be lost from a distance
		for ( int i = 1; i < levels.Count; i++ )
		{
			float more = MathF.Pow( 1.18f, MathF.Min( i, 6 ) );
			var data = levels[i].Data;
			for ( int at = 3; at < data.Length; at += 4 )
				data[at] = (byte)MathF.Min( data[at] * more, 255 );
		}

		levels.Reverse();
		return new TextureData( StrandMap + "|strands", ImageFormat.RGBA8888, full.Width, full.Height, levels.Count, levels.SelectMany( x => x.Data ).ToArray() );
	}

	protected override async Task<object> LoadAsync()
	{
		var host = Host;
		Prepare( host );
		if ( !ThreadSafe.IsMainThread )
			await GameTask.MainThread();

		bool sheets = kind == Kind.Sheets;
		var material = Material.Create( Path, "shaders/complex.shader" );
		material.Set( "g_tColor", sheets ? host.UseTexture( ReadStrands( host ) ) ?? Defaults.White : Defaults.White );
		material.Set( "g_tNormal", Defaults.Matte );
		material.Set( "g_tAmbientOcclusion", Defaults.White );
		material.Set( "g_tMetalness", Defaults.Black );
		material.Set( "g_flMetalness", 0f );
		material.Set( "g_vColorTint", sheets ? new Vector3( 0.24f, 0.15f, 0.05f ) : new Vector3( 0.26f, 0.15f, 0.055f ) );
		if ( kind != Kind.Flesh )
		{
			material.SetFeature( "F_TRANSLUCENT", 1 );
			material.Set( "g_flOpacityScale", sheets ? 0.65f : 1f );
		}
		if ( sheets )
			material.SetFeature( "F_RENDER_BACKFACES", 1 );
		material.SetFeature( "F_SELF_ILLUM", 1 );
		material.SetFeature( "F_SECONDARY_UV", 1 );
		material.Set( "g_bUseSecondaryUvForSelfIllum", 1 );
		material.Set( "g_tSelfIllumMask", host.UseTexture( sheets ? ReadGlow( host ) : ReadVeins( host ) ) ?? Defaults.White );
		material.Set( "g_vSelfIllumTint", Vector3.One );
		material.Set( "g_flSelfIllumBrightness", sheets ? 1.15f : 0.9f );
		material.Set( "g_flSelfIllumScale", 1f );
		material.Set( "g_flSelfIllumAlbedoFactor", 0f );
		material.Set( "g_vSelfIllumScrollSpeed", new Vector2( 0.03f, sheets ? 0.012f : 0 ) );
		return material;
	}
}

/// <summary>The knot of coral that the rest grows from.</summary>
internal sealed class CoralSeedModel : ResourceLoader<PreyGameMount>
{
	public const float Radius = 11;

	protected override async Task<object> LoadAsync()
	{
		var host = Host;
		if ( ThreadSafe.IsMainThread )
			return Create();
		CoralMaterial.Prepare( host );
		await GameTask.MainThread();
		return Create();
	}

	object Create()
	{
		var center = Vector3.Up * Radius;
		var flesh = new CoralMesh();
		flesh.AddLump( center, Radius * 0.62f, 5, 18 );

		var random = new Random( 11 );
		float Between( float least, float most ) => least + random.NextSingle() * (most - least);
		void Add( Vector3 a, Vector3 b, Vector3 c, Vector3 d, float thick, float end )
		{
			const int steps = 12;
			var path = new Vector3[steps + 1];
			var ahead = new Vector3[steps + 1];
			var across = new Vector3[steps + 1];
			var radius = new float[steps + 1];
			var along = new float[steps + 1];
			float begins = random.NextSingle();
			for ( int i = 0; i <= steps; i++ )
			{
				float t = (float)i / steps;
				path[i] = CoralPlan.Bend( a, b, c, d, t );
				ahead[i] = (CoralPlan.Bend( a, b, c, d, t + 0.02f ) - CoralPlan.Bend( a, b, c, d, t - 0.02f )).Normal;
				across[i] = CoralPlan.Beside( i == 0 ? Vector3.Zero : across[i - 1], ahead[i] );
				radius[i] = thick * (0.45f + 1.3f * (1 - t) * (1 - t)) * (1 - (1 - end) * MathF.Pow( t, 6 ));
				along[i] = begins + t * 0.6f;
			}
			flesh.Add( new CoralTube( path, ahead, across, radius, along, random.NextSingle(), 6 ) );
		}

		// It stands on some, and reaches up with others to where the rest begins
		const int legs = 14, arms = 11;
		for ( int leg = 0; leg < legs; leg++ )
		{
			float around = MathF.Tau * (leg + Between( 0, 0.6f )) / legs, length = Between( 16, 46 ), high = Between( 3, 20 );
			var way = new Vector3( MathF.Cos( around ), MathF.Sin( around ), 0 );
			var end = way * length - Vector3.Up;
			Add( center, center + way * length * 0.35f + Vector3.Up * high, end + Vector3.Up * high * 1.3f - way * length * 0.1f, end, Between( 0.5f, 1.5f ), 0.3f );
		}
		for ( int arm = 0; arm < arms; arm++ )
		{
			float around = MathF.Tau * (arm + Between( 0, 0.7f )) / arms, high = Between( 22, 50 ), wide = Between( 8, 20 );
			var way = new Vector3( MathF.Cos( around ), MathF.Sin( around ), 0 );
			Add( center, center + way * wide * 1.3f + Vector3.Up * high * 0.2f, center + way * wide * 1.1f + Vector3.Up * high * 0.7f, center + Vector3.Up * high + way * Between( 0, 6 ), Between( 0.45f, 1.2f ), 0 );
		}
		flesh.Measure();

		return Model.Builder.WithName( Path )
			.AddMesh( flesh.Create( Material.Load( PreyGameMount.CoralUri( "flesh" ) ) ) )
			.AddCollisionSphere( Radius, center )
			.Create();
	}
}
