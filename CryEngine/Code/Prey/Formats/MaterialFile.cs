using System;
using System.Collections.Generic;
using System.Linq;

namespace Prey.Formats;

/// <summary>One of the game's materials (.mtl), as far as it matters for how an alien looks.</summary>
internal sealed class MaterialFile
{
	/// <summary>A texture, how often it repeats, and how much of it goes by in a second.</summary>
	public readonly record struct Map( string Path, float TileU, float TileV, float MoveU, float MoveV );

	public string Name { get; private init; }
	public string Shader { get; private init; }
	public float[] Diffuse { get; private init; }
	public float[] Specular { get; private init; }

	/// <summary>Red, green, blue, and how strong.</summary>
	public float[] Emittance { get; private init; }
	public float AlphaTest { get; private init; }
	public float Opacity { get; private init; }

	/// <summary>How smooth it is where its texture says it's smoothest, up to 255.</summary>
	public float Shininess { get; private init; }

	/// <summary>Seen from behind as well.</summary>
	public bool TwoSided { get; private init; }

	/// <summary>Adds its light to what's behind it.</summary>
	public bool Additive { get; private init; }

	/// <summary>It lies on something else, and shows that through where it's clear.</summary>
	public bool Overlay { get; private init; }

	/// <summary>Which of its textures says where it glows, or null when it doesn't, however strong it's said to.</summary>
	public string GlowsBy { get; private init; }

	/// <summary>What a glass does to the light that comes through it, and how much it's like fog.</summary>
	public float[] Tint { get; private init; }
	public float Cloudiness { get; private init; }

	/// <summary>The colour of someone's eyes, or null when it's not of one.</summary>
	public float[] Iris { get; private init; }

	/// <summary>Of a person: wet eyes, thin hair, glasses.</summary>
	public bool IsEye => Shader.Equals( "Eye", StringComparison.OrdinalIgnoreCase );
	public bool IsHair => Shader.Equals( "Hair", StringComparison.OrdinalIgnoreCase );
	public bool IsLens => Shader.EndsWith( "Glass", StringComparison.OrdinalIgnoreCase );

	/// <summary>For particles: how far their picture is pushed about, how fast, and how often what pushes it repeats.</summary>
	public float Deform { get; private init; }
	public float DeformSpeed { get; private init; }
	public float DeformTile { get; private init; }

	/// <summary>How fast it flows along, and how much it bends what's seen through it.</summary>
	public float FlowSpeed { get; private init; }
	public float Refraction { get; private init; }
	public float Flow => Maps.ContainsKey( "Custom" ) ? FlowSpeed : 0;
	public bool Refracts => Refraction > 0 && !Additive && Emittance[3] <= 0 && Maps.ContainsKey( "Bumpmap" );
	public Dictionary<string, Map> Maps { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The texture that glows. One of the game's shaders is all glow, and has it where others have their colour.</summary>
	public Map? Glow => Maps.TryGetValue( "Emittance", out var glow ) || Maps.TryGetValue( "Diffuse", out glow ) && Shader.Equals( "ArkEmissive", StringComparison.OrdinalIgnoreCase ) ? glow : null;

	/// <summary>A Weaver's shield, which is only there while the game has it glow.</summary>
	public bool IsShell => Name.Contains( "Weaver_Shield", StringComparison.OrdinalIgnoreCase );

	/// <summary>Whether there's anything to see.</summary>
	public bool Drawn => !Shader.Equals( "NoDraw", StringComparison.OrdinalIgnoreCase ) && !Shader.StartsWith( "LightBeam", StringComparison.OrdinalIgnoreCase )
		&& !Name.Replace( "_", "" ).Contains( "ShadowShell", StringComparison.OrdinalIgnoreCase )
		// The shade that lids cast on an eye is a dark shell around it, which would only be in the way here
		&& !(IsEye && Name.Contains( "overlay", StringComparison.OrdinalIgnoreCase ))
		&& !(Shader.Equals( "ArkEmissive", StringComparison.OrdinalIgnoreCase ) && Emittance is { Length: > 3 } && Emittance[3] <= 0);

	/// <summary>Every material in the file: the parts of a mesh go by their number.</summary>
	public static MaterialFile[] Read( byte[] data, string path )
	{
		var root = CryXml.Read( data );
		var parts = root.Child( "SubMaterials" )?.Children;
		if ( parts is null or { Count: 0 } )
			return new[] { Read( root, path ) };

		var result = new MaterialFile[parts.Count];
		for ( int i = 0; i < result.Length; i++ )
			result[i] = Read( parts[i], path );
		return result;
	}

	/// <summary>A screen that has a picture on it.</summary>
	public static MaterialFile Screen( string picture )
	{
		var material = new MaterialFile { Name = "", Shader = "Monitor", Diffuse = new float[] { 1, 1, 1 }, Emittance = new float[] { 1, 1, 1, 8 }, Opacity = 1, Shininess = 10, GlowsBy = "Emittance", Tint = new float[] { 1, 1, 1 } };
		material.Maps["Diffuse"] = material.Maps["Emittance"] = new Map( picture, 1, 1, 0, 0 );
		return material;
	}

	static MaterialFile Read( CryXml node, string path )
	{
		const int twoSided = 2, additive = 4;
		int flags = (int)node.Number( "MtlFlags", 0 );
		var marks = (node["StringGenMask"] ?? "").Split( '%' );
		var more = node.Child( "PublicParams" );
		var material = new MaterialFile
		{
			Name = node["Name"] ?? "",
			Shader = node["Shader"] ?? "",
			Diffuse = node["Diffuse"] is null ? new float[] { 1, 1, 1 } : node.Numbers( "Diffuse", 3 ),
			Specular = node.Numbers( "Specular", 3 ),
			Emittance = node.Numbers( "Emittance", 4 ),
			AlphaTest = node.Number( "AlphaTest", 0 ),
			Opacity = node.Number( "Opacity", 1 ),
			Shininess = node.Number( "Shininess", 10 ),
			TwoSided = (flags & twoSided) != 0,
			Additive = (flags & additive) != 0,
			Overlay = marks.Contains( "DECAL" ),
			GlowsBy = marks.Contains( "EMITTANCE_MAP" ) ? "Emittance" : marks.Contains( "EMITTANCE_MAP_MASK" ) ? "Decal" : null,
			Iris = more?["IrisColor"] is null ? null : more.Numbers( "IrisColor", 3 ),
			Tint = more?["TintColor"] is null ? new float[] { 1, 1, 1 } : more.Numbers( "TintColor", 3 ),
			Deform = more?.Number( "DeformAmount", 0 ) ?? 0,
			DeformSpeed = more?.Number( "DeformAnimSpeed", 0 ) ?? 0,
			DeformTile = more?.Number( "DeformTile", 1 ) ?? 1,
			FlowSpeed = more?.Number( "FlowSpeed", 0 ) ?? 0,
			Refraction = more?.Number( "RefrBumpScale", 0 ) ?? 0,
			Cloudiness = more?.Number( "TintCloudiness", 0 ) ?? 0,
		};

		var folder = path.Substring( 0, path.LastIndexOf( '/' ) + 1 );
		foreach ( var texture in node.Child( "Textures" )?.Children ?? new() )
		{
			if ( texture["Map"] is not { } map || texture["File"] is not { Length: > 0 } file )
				continue;

			file = file.Replace( '\\', '/' );
			if ( file.StartsWith( "./", StringComparison.Ordinal ) )
				file = folder + file.Substring( 2 );
			// One that's a film names its first and last picture and how long each is there. Here it stays at the first
			int film = file.IndexOf( "##", StringComparison.Ordinal );
			if ( film > 0 && file.IndexOf( '_', film ) is var to and > 0 )
				file = file.Substring( 0, film ) + file.Substring( film + 2, to - film - 2 ) + ".dds";
			int dot = file.LastIndexOf( '.' );
			var tiling = texture.Child( "TexMod" );
			material.Maps[map] = new Map( (dot < 0 ? file : file.Substring( 0, dot )) + ".dds",
				tiling?.Number( "TileU", 1 ) ?? 1, tiling?.Number( "TileV", 1 ) ?? 1, Move( tiling, 'U' ), Move( tiling, 'V' ) );
		}
		return material;
	}

	/// <summary>Of the ways a texture can move, only going steadily one way is of use here.</summary>
	static float Move( CryXml tiling, char axis )
	{
		const float steady = 2;
		if ( tiling is null || tiling.Number( $"TexMod_{axis}OscillatorType", 0 ) != steady )
			return 0;
		return tiling.Number( $"TexMod_{axis}OscillatorRate", 0 ) * tiling.Number( $"TexMod_{axis}OscillatorAmplitude", 0 );
	}
}
