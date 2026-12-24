using System;
using System.Collections.Generic;

namespace BlackOps2.Formats;

public sealed class ZoneImage
{
	public string Name;
	public uint NameHash, PartHash;
	public int Width, Height;
	public bool Streamed;
	/// <summary>Small images stored in the zone itself: DXGI format and pixels.</summary>
	public int DxgiFormat;
	public byte[] Embedded;
	/// <summary>The zone to read <see cref="Embedded"/> from when it isn't kept in memory.</summary>
	public string EmbeddedZone;
}

public readonly record struct ZoneTexture( uint Slot, int Semantic, ZoneImage Image );

public sealed class ZoneMaterial
{
	public string Name;
	public int SortKey;
	public string TechniqueSet = "";
	public ZoneTexture[] Textures = [];
	/// <summary>First render state word: blend and alpha test bits.</summary>
	public uint StateBits;
	/// <summary>Settings for its shader, by the starts of their names.</summary>
	public Dictionary<string, (float X, float Y, float Z, float W)> Settings = [];
}

public readonly record struct ZoneBone( string Name, int Parent, float Qx, float Qy, float Qz, float Qw, float X, float Y, float Z )
{
	/// <summary>The position relative to the parent that animations add to. First-person arms leave it at zero.</summary>
	public (float X, float Y, float Z) Offset { get; init; }
}

public sealed class ZoneSurface
{
	public ZonePtr Vertices, Triangles;
	public int VertexCount, TriangleCount;
	/// <summary>Vertices with one to four bones, and where their weights are.</summary>
	public int[] BlendCounts;
	public ZonePtr? Blend;
	/// <summary>Runs of vertices that follow a single bone.</summary>
	public ZonePtr? Rigid;
	public int RigidCount;
	public ZoneMaterial Material;
}

public sealed class ZoneModel
{
	public string Name;
	public ZoneSurface[] Surfaces = [];
	public ZoneBone[] Bones = [];
	public int LodCount;
	/// <summary>What it's solid with, for models that are only there to be bumped into.</summary>
	public ZoneBrush[] Blocks = [];
}

/// <summary>Collects the models, materials and images found while a zone is walked.</summary>
public sealed class ZoneAssets( Zone zone )
{
	public readonly Dictionary<string, ZoneModel> Models = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, ZoneMaterial> Materials = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, ZoneImage> Images = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, ZoneAnimation> Animations = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, ZoneSound> Sounds = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, ZoneWeapon> Weapons = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, ZoneFont> Fonts = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, ZoneEffect> Effects = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Texts in the installed language, by their names.</summary>
	public readonly Dictionary<string, string> Texts = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>The level, in the zone of a map.</summary>
	public ZoneWorld World;
	/// <summary>Where the compiled scripts are, by their paths.</summary>
	readonly Dictionary<string, (ZonePtr At, int Size)> _scripts = new( StringComparer.OrdinalIgnoreCase );
	public ZoneClip Clip;
	public ZoneLamp[] Lamps = [];
	public ZoneNode[] Paths = [];
	public Dictionary<string, string>[] Entities = [];
	public ZoneSoundGroup[] SoundGroups = [];
	public ZoneSoundCurve[] SoundCurves = [];
	/// <summary>How many of each asset type the zone holds, nested ones included.</summary>
	public readonly Dictionary<string, int> Counts = [];

	sealed record TechniqueSet( string Name );

	internal object Read( string type, ZonePtr at )
	{
		Counts[type] = Counts.GetValueOrDefault( type ) + 1;
		return type switch
		{
			"Image" => Keep( Images, ReadImage( at ), x => x.Name ),
			"Material" => Keep( Materials, ReadMaterial( at ), x => x.Name ),
			"XModel" => Keep( Models, ReadModel( at ), x => x.Name ),
			"XAnimParts" => Keep( Animations, AnimReader.ReadHeader( zone, at ), x => x.Name ),
			"Sound" => ReadSounds( at ),
			"Weapon" => WeaponReader.Read( zone, at ) is { } weapon ? Keep( Weapons, weapon, x => x.Name ) : null,
			"Font" or "Font_s" => Keep( Fonts, ZoneFont.Read( zone, at ), x => x.Name ),
			"Fx" => Keep( Effects, ZoneEffect.Read( zone, at ), x => x.Name ),
			"Tracer" or "TracerDef" => ZoneTracer.Read( zone, at ),
			"WeaponCamo" => ZoneCamo.Read( zone, at ),
			"Localize" or "LocalizeEntry" => ReadText( at ),
			"SndDriverGlobals" => ReadMix( at ),
			"ComWorld" => Lamps = ZoneLight.ReadLamps( zone, at ),
			"GfxWorld" => World = ZoneWorld.Read( zone, at ),
			"ClipMap" or "ClipMapPvs" or "clipMap_t" => Clip = ZoneClip.Read( zone, at ),
			"GameWorldMp" => Paths = ZonePaths.Read( zone, at ),
			"MapEnts" => Entities = ZoneWorld.ReadEntities( zone, at ),
			"ScriptParseTree" or "RawFile" => Note( at ),
			"TechniqueSet" => new TechniqueSet( zone.String( at ) ),
			_ => null
		};
	}

	object Note( ZonePtr at )
	{
		if ( zone.String( at ) is { } name && (name.EndsWith( ".csc" ) || name.EndsWith( ".gsc" )) && zone.Pointer( at.At( 8 ) ) is { } text ) _scripts[name] = (text, (int)zone.U32( at.At( 4 ) ));
		return null;
	}

	/// <summary>The lists in some of the scripts, chosen by their paths.</summary>
	public IEnumerable<ZoneScript> ReadScripts( Func<string, bool> wanted )
	{
		foreach ( var (name, (at, size)) in _scripts )
			if ( wanted( name ) && ZoneScript.Read( zone.Bytes( at, size ).ToArray() ) is { } script ) yield return script;
	}

	object ReadText( ZonePtr at )
	{
		if ( zone.String( at.At( 4 ) ) is { Length: > 0 } name ) Texts.TryAdd( name, zone.String( at ) ?? "" );
		return null;
	}

	object ReadMix( ZonePtr at )
	{
		(SoundGroups, SoundCurves) = SoundBank.ReadMix( zone, at );
		return null;
	}

	object ReadSounds( ZonePtr at )
	{
		foreach ( var sound in SoundBank.ReadNames( zone, at ) ) Sounds.TryAdd( sound.Name, sound );
		return null;
	}

	static T Keep<T>( Dictionary<string, T> all, T item, Func<T, string> name )
	{
		// A leading comma marks a reference to an asset in another zone
		if ( name( item ) is { Length: > 0 } n && n[0] != ',' ) all[n] = item;
		return item;
	}

	ZoneImage ReadImage( ZonePtr at )
	{
		var image = new ZoneImage
		{
			Name = zone.String( at.At( 72 ) ),
			NameHash = zone.U32( at.At( 76 ) ),
			Width = zone.U16( at.At( 20 ) ),
			Height = zone.U16( at.At( 22 ) ),
			Streamed = zone.U8( at.At( 60 ) ) > 0,
			PartHash = zone.U32( at.At( 40 ) )
		};
		if ( zone.Pointer( at ) is { } data && zone.U32( data.At( 8 ) ) is > 0 and var size )
		{
			image.DxgiFormat = (int)zone.U32( data.At( 4 ) );
			image.Embedded = zone.Bytes( data.At( 12 ), (int)size ).ToArray();
		}
		return image;
	}

	ZoneMaterial ReadMaterial( ZonePtr at )
	{
		var material = new ZoneMaterial
		{
			Name = zone.String( at ),
			SortKey = zone.U8( at.At( 9 ) ),
			TechniqueSet = zone.AssetAt<TechniqueSet>( at.At( 92 ) )?.Name ?? ""
		};
		if ( zone.Pointer( at.At( 96 ) ) is { } table )
		{
			material.Textures = new ZoneTexture[zone.U8( at.At( 84 ) )];
			for ( int i = 0; i < material.Textures.Length; i++ )
			{
				var t = table.At( i * 16 );
				material.Textures[i] = new( zone.U32( t ), zone.U8( t.At( 7 ) ), zone.AssetAt<ZoneImage>( t.At( 12 ) ) );
			}
		}
		if ( zone.U8( at.At( 86 ) ) > 0 && zone.Pointer( at.At( 104 ) ) is { } states ) material.StateBits = zone.U32( states );
		if ( zone.Pointer( at.At( 100 ) ) is { } settings )
			for ( int i = 0; i < zone.U8( at.At( 85 ) ); i++ )
			{
				var s = settings.At( i * 32 );
				var name = System.Text.Encoding.Latin1.GetString( zone.Bytes( s.At( 4 ), 12 ) ).TrimEnd( '\0' );
				material.Settings[name] = (zone.F32( s.At( 16 ) ), zone.F32( s.At( 20 ) ), zone.F32( s.At( 24 ) ), zone.F32( s.At( 28 ) ));
			}
		return material;
	}

	/// <summary>The start of the names of models that keep players inside of a part of a map.</summary>
	const string BorderName = "zm_collision_";

	/// <summary>What a model is solid with.</summary>
	ZoneBrush[] ReadBlocks( ZonePtr at )
	{
		const int blockSize = 68;
		var blocks = new List<ZoneBrush>();
		if ( zone.U8( at.At( 220 ) ) == 0 || zone.Pointer( at.At( 224 ) ) is not { } map || zone.Pointer( map ) is not { } list || zone.Pointer( list.At( 4 ) ) is not { } all ) return [];
		for ( int i = 0; i < zone.U32( list ); i++ )
		{
			var block = all.At( i * blockSize );
			if ( zone.Pointer( block ) is { } brush )
			{
				blocks.Add( ZoneClip.ReadBrush( zone, brush ) );
				continue;
			}
			// A box: which way its sides go, where its middle is and half its size
			var n = new float[15];
			for ( int k = 0; k < n.Length; k++ ) n[k] = zone.F32( block.At( 8 + k * 4 ) );
			var corners = new float[24];
			for ( int k = 0; k < corners.Length; k++ )
			{
				int axis = k % 3;
				corners[k] = n[9 + axis];
				for ( int side = 0; side < 3; side++ ) corners[k] += n[side * 3 + axis] * n[12 + side] * ((k / 3 >> side & 1) * 2 - 1);
			}
			blocks.Add( new( corners, ZoneClip.Solid ) );
		}
		return blocks.ToArray();
	}

	ZoneModel ReadModel( ZonePtr at )
	{
		var model = new ZoneModel { Name = zone.String( at ), LodCount = zone.U16( at.At( 196 ) ) };
		if ( model.Name?.StartsWith( BorderName ) == true ) model.Blocks = ReadBlocks( at );

		// The first level of detail is the best one
		int total = zone.U8( at.At( 6 ) ), count = zone.U16( at.At( 44 ) ), first = zone.U16( at.At( 46 ) );
		if ( zone.Pointer( at.At( 32 ) ) is { } surfaces )
		{
			var materials = zone.Pointer( at.At( 36 ) );
			model.Surfaces = new ZoneSurface[Math.Max( 0, Math.Min( count, total - first ) )];
			for ( int i = 0; i < model.Surfaces.Length; i++ )
			{
				var s = surfaces.At( (first + i) * 80 );
				var surface = model.Surfaces[i] = new ZoneSurface { Material = materials is { } m ? zone.AssetAt<ZoneMaterial>( m.At( (first + i) * 4 ) ) : null };
				if ( zone.Pointer( s.At( 32 ) ) is not { } vertices || zone.Pointer( s.At( 12 ) ) is not { } triangles ) continue;
				surface.Vertices = vertices;
				surface.Triangles = triangles;
				surface.VertexCount = zone.U16( s.At( 4 ) );
				surface.TriangleCount = zone.U16( s.At( 6 ) );
				surface.BlendCounts = [zone.U16( s.At( 16 ) ), zone.U16( s.At( 18 ) ), zone.U16( s.At( 20 ) ), zone.U16( s.At( 22 ) )];
				surface.Blend = zone.Pointer( s.At( 24 ) );
				surface.RigidCount = zone.U8( s.At( 1 ) );
				surface.Rigid = zone.Pointer( s.At( 40 ) );
			}
		}

		int bones = zone.U8( at.At( 4 ) ), roots = zone.U8( at.At( 5 ) );
		if ( bones > 0 && zone.Pointer( at.At( 8 ) ) is { } names && zone.Pointer( at.At( 28 ) ) is { } pose )
		{
			var parents = zone.Pointer( at.At( 12 ) );
			var offsets = zone.Pointer( at.At( 20 ) );
			model.Bones = new ZoneBone[bones];
			for ( int i = 0; i < bones; i++ )
			{
				int name = zone.U16( names.At( i * 2 ) );
				var b = pose.At( i * 32 );
				model.Bones[i] = new( name < zone.ScriptStrings.Length ? zone.ScriptStrings[name] : $"bone{i}",
					i < roots || parents is not { } p ? -1 : i - zone.U8( p.At( i - roots ) ),
					zone.F32( b ), zone.F32( b.At( 4 ) ), zone.F32( b.At( 8 ) ), zone.F32( b.At( 12 ) ),
					zone.F32( b.At( 16 ) ), zone.F32( b.At( 20 ) ), zone.F32( b.At( 24 ) ) )
				{
					Offset = i >= roots && offsets is { } o ? (zone.F32( o.At( (i - roots) * 12 ) ), zone.F32( o.At( (i - roots) * 12 + 4 ) ), zone.F32( o.At( (i - roots) * 12 + 8 ) )) : default
				};
			}
		}
		return model;
	}
}
