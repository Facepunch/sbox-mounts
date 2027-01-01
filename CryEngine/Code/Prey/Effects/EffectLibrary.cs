using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Prey.Formats;
using Prey.Textures;
using Numerics = System.Numerics;

namespace Prey.Effects;

/// <summary>What one kind of particle is covered in.</summary>
internal sealed class EffectLook
{
	public RenderAttributes Attributes { get; } = new();
	public Vector3 Color { get; init; }

	/// <summary>How much light it gives off.</summary>
	public Vector3 Glow { get; init; }
	public bool Additive { get; init; }

	/// <summary>It bends what's behind it.</summary>
	public bool Refracts { get; init; }

	/// <summary>Pictures across and down, how softly it ends at what's behind it, and how much it refracts, or -1 when only a part of it glows.</summary>
	public Vector4 Kind { get; set; }

	/// <summary>How far its picture is pushed about, how fast, how often what pushes repeats, and whether it flows.</summary>
	public Vector4 Bending { get; set; }

	/// <summary>What it's in the shape of, three corners for each piece in the game's metres, or null for a flat picture.</summary>
	public (Numerics.Vector3 At, Numerics.Vector2 Uv)[] Shape { get; set; }

	/// <summary>How bright something is here that the game says has this much light: it goes from 1 to thousands, which is too much for s&amp;box.</summary>
	public static float Bright( float light ) => light <= 0 ? 0 : MathF.Min( 0.9f * MathF.Pow( light, 0.25f ), 9 );
}

/// <summary>A kind of particle, with all that's needed to show it.</summary>
internal sealed class EffectPart
{
	public ParticleLayer Layer { get; init; }

	/// <summary>Null for those that are never seen, and only have others come off them.</summary>
	public EffectLook Look { get; init; }
	public EffectPart[] Beside { get; init; }
	public EffectPart[] AtStart { get; init; }
	public EffectPart[] AtDeath { get; init; }
	public EffectPart[] AtHit { get; init; }
}

/// <summary>The game's own effects, made ready as they're needed. Main thread only.</summary>
internal sealed class EffectLibrary( PreyGameMount host )
{
	/// <summary>No picture is larger than this. They're mostly seen for a moment.</summary>
	const int MaxSize = 512;

	Task<ParticleFile> file;
	readonly Dictionary<string, EffectPart> ready = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Task> making = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Task<EffectLook>> looks = new( StringComparer.OrdinalIgnoreCase );
	Material material;

	/// <summary>What all of them are drawn with, or null when it isn't there.</summary>
	public Material Material
	{
		get
		{
			if ( material is null || !material.IsValid() )
				material = Material.FromShader( "shaders/prey_particle.shader" );
			return material;
		}
	}

	Task<ParticleFile> File => file ??= GameTask.RunInThreadAsync( () => new ParticleFile( host.Files.Read ) );

	/// <summary>An effect, or null when it isn't ready yet or there's none like it. The first time, this has it made ready.</summary>
	public EffectPart Get( string name )
	{
		if ( string.IsNullOrEmpty( name ) || Application.IsDedicatedServer )
			return null;
		if ( ready.TryGetValue( name, out var effect ) )
			return effect;
		_ = Prepare( name );
		return null;
	}

	/// <summary>Whether it has been looked for already.</summary>
	public bool Knows( string name ) => ready.ContainsKey( name );

	/// <summary>What a creature wears, once that's known.</summary>
	public async Task<ParticleFile.Worn[]> Set( string name )
	{
		// A single effect goes in the middle
		if ( name.Contains( '.' ) )
			return new[] { new ParticleFile.Worn( "", name, default, default ) };
		var known = await File;
		await GameTask.MainThread();
		return known.Set( name );
	}

	readonly Dictionary<string, Task<IReadOnlyDictionary<string, EffectPlaces.Place>>> places = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Where on a creature effects go, by the game's names for that.</summary>
	public Task<IReadOnlyDictionary<string, EffectPlaces.Place>> Places( CreatureKind kind )
	{
		if ( !places.TryGetValue( kind.Look, out var task ) || task.IsFaulted || task.IsCanceled )
			places[kind.Look] = task = GameTask.RunInThreadAsync( () => EffectPlaces.Read( host, kind ) );
		return task;
	}

	/// <summary>Has a set made ready, or a single effect.</summary>
	public async Task PrepareSet( string name )
	{
		await Prepare( (await Set( name )).Select( x => x.Effect ).ToArray() );
	}

	/// <summary>Has all of these made ready.</summary>
	public Task Prepare( params string[] names ) => Application.IsDedicatedServer ? Task.CompletedTask : GameTask.WhenAll( names.Where( x => !string.IsNullOrEmpty( x ) ).Distinct( StringComparer.OrdinalIgnoreCase ).Select( One ).ToArray() );

	Task One( string name )
	{
		if ( !making.TryGetValue( name, out var task ) || task.IsFaulted || task.IsCanceled )
			making[name] = task = Make( name );
		return task;
	}

	async Task Make( string name )
	{
		try
		{
			var known = await File;
			var layer = await GameTask.RunInThreadAsync( () => known.Effect( name ) ?? Vehicles.ShuttleFlame.Read( host, name ) );
			await GameTask.MainThread();
			var part = layer is null ? null : await Make( layer );
			await GameTask.MainThread();
			ready[name] = part;
		}
		catch ( OperationCanceledException )
		{
			making.Remove( name );
		}
		catch ( Exception e )
		{
			await GameTask.MainThread();
			ready[name] = null;
			Log.Warning( $"Prey: no {name}: {e.Message}" );
		}
	}

	async Task<EffectPart> Make( ParticleLayer layer )
	{
		// Solid parts aren't shown, other than rings of light, but what comes off them is
		var look = layer.Count.Nothing || layer.Light || layer.Model is not null && !IsRing( layer ) || layer.Alpha.Nothing ? null : await Look( layer );
		var made = new List<(ParticleFrom From, EffectPart Part)>();
		foreach ( var child in layer.Children )
			made.Add( (child.From, await Make( child )) );
		EffectPart[] Those( ParticleFrom from ) => made.Where( x => x.From == from ).Select( x => x.Part ).ToArray();
		return new EffectPart { Layer = layer, Look = look, Beside = Those( ParticleFrom.Emitter ), AtStart = Those( ParticleFrom.Start ), AtDeath = Those( ParticleFrom.Death ), AtHit = Those( ParticleFrom.Hit ) };
	}

	static bool IsRing( ParticleLayer layer ) => layer.Material is not null && layer.Model.Contains( "helix", StringComparison.OrdinalIgnoreCase );

	/// <summary>Any thread.</summary>
	(Numerics.Vector3, Numerics.Vector2)[] ReadShape( string path )
	{
		path = path.Replace( '\\', '/' );
		if ( (host.Files.Read( path + "m" ) ?? host.Files.Read( path )) is not { } data )
			return null;
		var skin = SkinFile.Read( data );
		return skin.Indices.Length is 0 or > 900 ? null : Array.ConvertAll( skin.Indices, x => (skin.Vertices[x].Position, skin.Vertices[x].Uv) );
	}

	Task<EffectLook> Look( ParticleLayer layer )
	{
		var key = $"{layer.Material ?? layer.Texture}|{layer.Additive}|{layer.TilesX}|{layer.TilesY}|{layer.Soft}|{layer.Facing == ParticleFacing.Surface}|{layer.Model}";
		if ( !looks.TryGetValue( key, out var task ) || task.IsFaulted || task.IsCanceled )
			looks[key] = task = MakeLook( layer );
		return task;
	}

	static string Dds( string path )
	{
		path = path.Replace( '\\', '/' );
		int dot = path.LastIndexOf( '.' );
		return (dot > path.LastIndexOf( '/' ) ? path.Substring( 0, dot ) : path) + ".dds";
	}

	async Task<EffectLook> MakeLook( ParticleLayer layer )
	{
		var files = host.Files;
		var (made, picture, mask, bend) = await GameTask.RunInThreadAsync( () =>
		{
			MaterialFile of = null;
			if ( layer.Material is { } path && files.Read( path.Replace( '\\', '/' ) + ".mtl" ) is { } data )
				of = MaterialFile.Read( data, path.Replace( '\\', '/' ) )[0];
			string Map( string map ) => of is not null && of.Maps.TryGetValue( map, out var found ) ? found.Path : null;
			// What pushes the picture about, or what bends the light
			var bends = of is null ? null : of.Refracts ? Map( "Bumpmap" ) : of.Deform > 0 || of.Flow > 0 ? Map( "Custom" ) : null;
			var glows = of is null ? null : Map( "Detail" ) ?? Map( "Emittance" );
			return (of, Read( Map( "Diffuse" ) ?? (layer.Texture is null ? null : Dds( layer.Texture )) ), Read( glows ), Read( bends ));
		} );
		var shape = layer.Model is { } solid ? await GameTask.RunInThreadAsync( () => ReadShape( solid ) ) : null;
		await GameTask.MainThread();
		if ( host.UseTexture( picture ) is not { } shown )
			return null;

		var flash = made?.Emittance ?? new float[4];
		float strength = EffectLook.Bright( flash[3] );
		var look = new EffectLook
		{
			Color = made is null ? Vector3.One : new Vector3( made.Diffuse[0], made.Diffuse[1], made.Diffuse[2] ),
			// Foam that's still wet gets nearly all of its color from how it shines, which nothing here does
			Glow = made is not null && strength <= 0 && !layer.Additive && layer.Material.Contains( "gloogun", StringComparison.OrdinalIgnoreCase ) ? new Vector3( 2.6f, 2.1f, 1.4f ) : new Vector3( flash[0], flash[1], flash[2] ) * strength,
			// A glow on black with nothing see-through can only be meant to be added
			Additive = layer.Additive || (made?.Additive ?? false) || strength > 0 && picture.Format == ImageFormat.DXT1,
			Refracts = made?.Refracts ?? false,
		};
		look.Shape = shape;
		var attributes = look.Attributes;
		attributes.Set( "Picture", shown );
		var masked = host.UseTexture( mask );
		attributes.Set( "Mask", masked ?? Texture.White );
		var bent = host.UseTexture( bend );
		attributes.Set( "Bend", bent ?? Texture.White );
		// It goes round about twice as fast as it seems to be meant to when taken as it is
		look.Bending = bent is null || made.Refracts ? Vector4.Zero : made.Deform > 0 ? new Vector4( made.Deform, made.DeformSpeed, made.DeformTile, 0 ) : new Vector4( 0.06f, MathF.Min( made.FlowSpeed * 0.05f, 0.8f ), 1, 1 );
		look.Kind = new Vector4( layer.TilesX, layer.TilesY, layer.Facing == ParticleFacing.Surface ? 0 : layer.Soft ? 14 : 3, look.Refracts && bent is not null ? made.Refraction * 0.6f : masked is not null ? -1 : 0 );
		attributes.SetCombo( "D_BLEND", look.Additive && !look.Refracts ? 1 : 0 );
		return look;
	}

	/// <summary>One of the game's pictures that's only light. Null when it isn't there.</summary>
	public async Task<EffectLook> Plain( string path )
	{
		var picture = await GameTask.RunInThreadAsync( () => Read( path ) );
		await GameTask.MainThread();
		if ( host.UseTexture( picture ) is not { } shown )
			return null;
		var look = new EffectLook { Color = Vector3.One, Additive = true, Kind = new Vector4( 1, 1, 0, 0 ) };
		look.Attributes.Set( "Picture", shown );
		look.Attributes.Set( "Mask", Texture.White );
		look.Attributes.Set( "Bend", Texture.White );
		look.Attributes.SetCombo( "D_BLEND", 1 );
		return look;
	}

	/// <summary>Any thread.</summary>
	TextureData Read( string path )
	{
		if ( path is null )
			return null;
		return host.ReadTexture( $"effect/{path}", () =>
		{
			if ( DdsFile.Read( host.Files.Read, path, MaxSize ) is not { } file || file.Mips.Count == 0 )
				return null;
			var name = $"mount://{PreyGameMount.Id}/effects/{path.ToLowerInvariant()}.vtex";
			var mip = file.Mips[0];
			var format = file.Format switch { DdsFile.Packing.Bc1 => ImageFormat.DXT1, DdsFile.Packing.Bc3 => ImageFormat.DXT5, DdsFile.Packing.Bc7 => ImageFormat.BC7, DdsFile.Packing.Bc5 or DdsFile.Packing.Bc5Signed => ImageFormat.ATI2N, _ => ImageFormat.RGBA8888 };
			if ( format == ImageFormat.RGBA8888 )
				return Pixels.From( file ) is { } plain ? new TextureData( name, format, plain.Width, plain.Height, 1, plain.Data ) : null;

			// Only as many as follow on from each other
			var mips = file.Mips.TakeWhile( ( x, i ) => x.Width == Math.Max( mip.Width >> i, 1 ) && x.Height == Math.Max( mip.Height >> i, 1 ) && x.Width >= 4 && x.Height >= 4 ).ToArray();
			var data = mips.Reverse().SelectMany( x => x.Data ).ToArray();
			if ( file.Format == DdsFile.Packing.Bc5Signed )
			{
				// From -1 to 1 to from 0 to 1: the two ends of each block say what's between them
				for ( int i = 0; i + 7 < data.Length; i += 8 )
				{
					data[i] ^= 0x80;
					data[i + 1] ^= 0x80;
				}
			}
			return new TextureData( name, format, mip.Width, mip.Height, mips.Length, data );
		} );
	}
}

/// <summary>The places on a creature that the game puts effects at.</summary>
internal static class EffectPlaces
{
	public readonly record struct Place( string Bone, Transform At );

	/// <summary>Any thread.</summary>
	public static IReadOnlyDictionary<string, Place> Read( PreyGameMount host, CreatureKind kind )
	{
		var result = new Dictionary<string, Place>( StringComparer.OrdinalIgnoreCase );
		var rig = host.GetSource( kind.Rig );
		// A tentacle doesn't stand here the way that these are meant for
		if ( rig.Straight is not null )
			return result;
		foreach ( var (name, place) in CharacterFile.Read( host.Files.Read, kind.CharacterPath ).Places )
		{
			int bone = rig.IndexOf( place.Bone );
			if ( bone < 0 )
				continue;
			var at = new Transform( Space.Point( place.Position ), Space.Turn( place.Rotation ) );
			result[name] = new Place( rig.Names[bone], place.Relative ? at : rig.Bind[bone].ToLocal( at ) );
		}
		return result;
	}
}
