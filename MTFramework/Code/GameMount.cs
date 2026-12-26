using System;
using DeadRising.Formats;
using DeadRising.Formats.Arc;
using DeadRising.Formats.Audio;
using DeadRising.Formats.Models;

namespace DeadRising.Mount;

/// <summary>
/// Serves Dead Rising (2016 Steam release) straight from the user's install: stage models, textures,
/// music, sound effects, and one scene per mall area. Nothing is copied out of the game.
/// </summary>
public sealed class GameMount : BaseGameMount
{
	public const long AppId = 427190;
	const string Native = "nativeWin64";

	public override string Ident => "deadrising";
	public override string Title => "Dead Rising";

	/// <summary>The section the game starts in, the only one listed as a map.</summary>
	const string StartSection = "stage1";
	public override long? SteamAppId => AppId;

	BaseFileSystem _fs;
	Dictionary<string, IndexedEntry> _index = new( StringComparer.Ordinal );
	readonly OnceCache<ModFile> _mods = new();
	readonly OnceCache<StageGeometry> _geometry = new();
	readonly OnceCache<IReadOnlyList<PcmClip>> _banks = new();
	readonly Dictionary<string, Material> _materials = new( StringComparer.Ordinal );
	TextureResolver _textures = new( Array.Empty<string>() );
	const string ShaderPath = "shaders/deadrising.shader";
	bool? _shaderFound;

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) )
			return;

		_fs = context.GetFileSystem( AppId );
		IsInstalled = _fs is not null;
	}

	protected override void Shutdown()
	{
		_mods.Clear();
		_geometry.Clear();
		_banks.Clear();
		lock ( _materials ) _materials.Clear();
		_index = new( StringComparer.Ordinal );
		_textures = new TextureResolver( Array.Empty<string>() );
		_shaderFound = null;
	}

	protected override Task Mount( MountContext context )
	{
		Shutdown();
		_banksListed = _clipsListed = 0;

		var tables = new List<(string, IReadOnlyList<ArcEntry>)>();
		foreach ( var rel in Find( Native, "*.arc" ) )
		{
			if ( MountIndex.IsPlatformVariant( rel ) ) continue;
			try
			{
				using var arc = ArcArchive.Open( _fs.OpenRead( rel, FileMode.Open ), rel );
				tables.Add( (rel, arc.Entries) );
			}
			catch ( Exception e )
			{
				context.AddError( $"{rel}: {e.Message}" );
			}
		}
		_index = MountIndex.Build( tables );
		_textures = new TextureResolver( _index.Keys, Brightness );

		foreach ( var path in _index.Keys )
		{
			if ( path.EndsWith( ".tex", StringComparison.Ordinal ) )
				context.Add( ResourceType.Texture, path, new TextureLoader( path ) );
			else if ( path.EndsWith( ".mod", StringComparison.Ordinal ) )
				context.Add( ResourceType.Model, path, new ModelLoader( path ) );
		}

		// Zombie kits: each look (the head, torso, arms and legs it wears) is a model of its own beside the kit.
		var looks = new List<string>();
		foreach ( var param in _index.Keys.Where( k => k.StartsWith( "model/em/", StringComparison.Ordinal ) && k.EndsWith( ZombieKits.ParamExtension, StringComparison.Ordinal ) ).Order( StringComparer.Ordinal ).ToList() )
		{
			var mod = param[..^ZombieKits.ParamExtension.Length] + ".mod";
			if ( !_index.ContainsKey( mod ) ) continue;
			try
			{
				var kit = ZombieKits.Parse( ReadEntry( param ) );
				_kits[mod] = kit;
				for ( int look = 0; look < kit.Looks.Count; look++ )
				{
					var path = ZombieKits.LookPath( mod, look );
					context.Add( ResourceType.Model, path, new ZombieModelLoader( mod, look ) );
					if ( ZombieKits.IsCrowdKit( mod ) ) looks.Add( path );
				}
			}
			catch ( Exception e ) { Error( context, $"{param}: {e.Message}" ); }
		}
		ZombieLooks = looks;

		// Survivors: the people on the crowd's own skeleton who have a spot of their own in an area.
		var survivors = new List<SurvivorPlacement>();
		var crowd = Mod( "model/em/em01/em01.mod" );
		foreach ( var marker in _index.Keys.Where( k => k.StartsWith( Survivors.MarkerFolder, StringComparison.Ordinal ) ).Order( StringComparer.Ordinal ).ToList() )
		{
			if ( crowd is null || !Survivors.TryParseMarkerPath( marker, out var area, out _ ) ) continue;
			try
			{
				foreach ( var (npc, at) in Survivors.Encounters( Survivors.Markers( ReadEntry( marker ) ) ) )
				{
					var mod = Survivors.ModelFor( npc );
					if ( !_index.ContainsKey( mod ) ) continue;
					if ( Mod( mod ) is not { } person || !Survivors.Fits( person, crowd ) ) { Release( mod ); continue; }
					var path = mod[..^4] + "_survivor.mod";
					if ( !survivors.Any( s => s.Path == path ) ) context.Add( ResourceType.Model, path, new ZombieModelLoader( mod, ZombieModelLoader.WholeModel ) );
					var lift = Idle( mod ) is { } idle ? Survivors.Lift( person, idle ) : 0;
					survivors.Add( new SurvivorPlacement( area, npc, path, at, lift ) );
					Release( mod );
				}
			}
			catch ( Exception e ) { Error( context, $"{marker}: {e.Message}" ); }
		}
		Release( "model/em/em01/em01.mod" );
		SurvivorPlacements = survivors;

		foreach ( var rel in Find( $"{Native}/sound", "*.ast" ) )
			context.Add( ResourceType.Sound, Relative( rel ), new MusicLoader( rel ) );

		// Sound effect banks: the PA announcements are loose files, everything else is in the archives.
		foreach ( var rel in Find( $"{Native}/sound", "*.snd" ) )
		{
			try { AddClips( context, Relative( rel ), rel, false, SndlBank.ClipNumbers( ReadLooseHead( rel, SndlBank.HeaderBytes ) ) ); }
			catch ( Exception e ) { Error( context, $"{rel}: {e.Message}" ); }
		}
		foreach ( var group in _index.Values.Where( e => e.Path.EndsWith( ".sreq", StringComparison.Ordinal ) ).GroupBy( e => e.Archive ) )
		{
			try
			{
				using var s = _fs.OpenRead( group.Key, FileMode.Open );
				foreach ( var e in group )
					AddClips( context, e.Path, e.Path, true, SndlBank.ClipNumbers( ArcArchive.ReadEntryPrefix( s, e.Entry, SndlBank.HeaderBytes ) ) );
			}
			catch ( Exception e ) { Error( context, $"{group.Key}: {e.Message}" ); }
		}

		var areas = MallAreas.Group( _index.Keys );
		AreaIds = new HashSet<string>( areas.Select( a => a.Id ), StringComparer.Ordinal );
		// One whole section per stage (hall, shops and upper floors together). Like the game, the mall is never
		// loaded whole: all of it at once is more than s&box can hold, and sections are reached through doorways.
		// Only the first is offered as a map: the rooftop, security room and Entrance Plaza, where the game starts.
		// The others are left out of the map list but stay loadable, for the doors that lead into them.
		foreach ( var section in MallAreas.Sections( areas ) )
		{
			var loader = new AreaSceneLoader( section.Areas, section.Stage );
			if ( section.Stage != StartSection ) loader.Flags = ResourceFlags.DeveloperOnly;
			context.Add( ResourceType.Scene, $"scenes/{section.Stage}.scene", loader );
		}

		Log.Info( $"Dead Rising: {_index.Count} archive entries, {areas.Count} areas, {_banksListed} sound banks with {_clipsListed} clips" );
		IsMounted = _index.Count > 0;
		return Task.CompletedTask;
	}

	int _banksListed, _clipsListed;

	void AddClips( MountContext context, string listedAs, string bank, bool archived, IReadOnlyList<int> numbers )
	{
		_banksListed++;
		_clipsListed += numbers.Count;
		foreach ( var n in numbers )
			context.Add( ResourceType.Sound, $"{listedAs}/{n:D3}.wav", new ClipLoader( bank, archived, n ) );
	}

	void Error( MountContext context, string message )
	{
		Log.Warning( message );
		context.AddError( message );
	}

	/// <summary>Paths under <paramref name="dir"/> relative to the install root, whatever form FindFile returns.</summary>
	IEnumerable<string> Find( string dir, string pattern )
	{
		if ( _fs is null || !_fs.DirectoryExists( dir ) ) yield break;
		foreach ( var f in _fs.FindFile( dir, pattern, true ).OrderBy( f => f, StringComparer.Ordinal ) )
		{
			var p = f.Replace( '\\', '/' ).TrimStart( '/' );
			yield return p.StartsWith( dir + "/", StringComparison.OrdinalIgnoreCase ) ? p : $"{dir}/{p}";
		}
	}

	static string Relative( string rel ) => AssetPath.Normalize( rel[(Native.Length + 1)..] );

	readonly Dictionary<string, ZombieKit> _kits = new( StringComparer.Ordinal );

	internal ZombieKit Kit( string modPath ) => _kits.GetValueOrDefault( modPath );

	readonly Dictionary<string, LmtMotion[]> _motions = new( StringComparer.Ordinal );

	/// <summary>The standing idle a zombie kit plays, from its motion list; null (with a warning) when it can't be read.</summary>
	internal LmtMotion Idle( string modPath ) => IsSurvivor( modPath )
		? Motion( Survivors.Motions, Survivors.IdleMotion )
		: Motion( ZombieKits.MotionsFor( modPath ), ZombieKits.IdleMotion );

	/// <summary>The kit's forward shamble; null for a survivor, who stands where it waits.</summary>
	internal LmtMotion Walk( string modPath ) => IsSurvivor( modPath ) ? null : Motion( ZombieKits.MotionsFor( modPath ), ZombieKits.WalkMotion( modPath ) );

	static bool IsSurvivor( string modPath ) => modPath.StartsWith( "model/npc/", StringComparison.Ordinal );

	LmtMotion Motion( string file, int slot )
	{
		lock ( _motions )
		{
			if ( !_motions.TryGetValue( file, out var motions ) )
			{
				try { motions = ReadEntry( file ) is { } data ? Lmt.Parse( data ) : null; }
				catch ( Exception e ) { Log.Warning( $"{file}: {e.Message}" ); }
				if ( motions is null ) Log.Warning( $"{file}: can't read these motions" );
				_motions[file] = motions;
			}
			return motions is not null && slot < motions.Length ? motions[slot] : null;
		}
	}

	/// <summary>Every zombie look, as model paths (see <see cref="ZombieKits.LookPath"/>).</summary>
	internal IReadOnlyList<string> ZombieLooks { get; private set; } = [];

	/// <summary>Each survivor's spot: its area, its model (served path), where it waits (MT cm) and how far its idle lifts its feet.</summary>
	internal sealed record SurvivorPlacement( string Area, string Npc, string Path, System.Numerics.Vector3 Stand, float Lift );

	internal IReadOnlyList<SurvivorPlacement> SurvivorPlacements { get; private set; } = [];

	/// <summary>Every area with stage models; doors to any other (story-only) area are left out.</summary>
	internal IReadOnlySet<string> AreaIds { get; private set; } = new HashSet<string>();

	internal string MountPath( string path ) => $"mount://{Ident}/{path}";

	/// <summary>The engine serves a registered path with its resource extension appended (x.mod → x.mod.vmdl).</summary>
	internal string ModelPath( string modPath ) => MountPath( modPath ) + ".vmdl";

	internal string TexturePath( string texPath ) => MountPath( texPath ) + ".vtex";

	/// <summary>A 1×1 flat normal in the shader's hemi-octahedral packing (0.5 in green and alpha), fairly rough.</summary>
	static readonly Lazy<Texture> FlatNormal = new( () =>
		Texture.Create( 1, 1, ImageFormat.RGBA8888 ).WithName( "deadrising/flat_normal" ).WithData( new byte[] { 200, 128, 200, 128 } ).Finish() );

	readonly Dictionary<string, IReadOnlyList<SndlRequest?>> _requests = new( StringComparer.Ordinal );

	/// <summary>A sound bank's cue table (<c>sound/se/x.sreq</c>), read once; empty if the bank isn't there.</summary>
	internal IReadOnlyList<SndlRequest?> Requests( string bank )
	{
		if ( _requests.TryGetValue( bank, out var requests ) ) return requests;
		requests = [];
		try
		{
			if ( _index.TryGetValue( bank, out var e ) )
			{
				using var s = _fs.OpenRead( e.Archive, FileMode.Open );
				requests = SndlBank.Requests( ArcArchive.ReadEntryPrefix( s, e.Entry, SndlBank.HeaderBytes ) );
			}
			else Log.Info( $"{bank}: not in the game's archives, so nothing plays from it" );
		}
		catch ( Exception x ) { Log.Warning( $"{bank}: {x.Message}" ); }
		return _requests[bank] = requests;
	}

	readonly Dictionary<string, IReadOnlyList<int>> _clipNumbers = new( StringComparer.Ordinal );

	/// <summary>The numbers of the clips a bank holds (empty when it isn't in the game's archives).</summary>
	internal IReadOnlyList<int> ClipNumbers( string bank )
	{
		if ( _clipNumbers.TryGetValue( bank, out var numbers ) ) return numbers;
		numbers = [];
		try
		{
			if ( _index.TryGetValue( bank, out var e ) )
			{
				using var s = _fs.OpenRead( e.Archive, FileMode.Open );
				numbers = SndlBank.ClipNumbers( ArcArchive.ReadEntryPrefix( s, e.Entry, SndlBank.HeaderBytes ) );
			}
		}
		catch ( Exception x ) { Log.Warning( $"{bank}: {x.Message}" ); }
		return _clipNumbers[bank] = numbers;
	}

	/// <summary>The path a bank's clip is served at.</summary>
	internal string ClipPath( string bank, int clip ) => MountPath( $"{bank}/{clip:D3}.wav" );

	/// <summary>
	/// A kit's moans, at rest [0] and while following someone [1], as the paths of their clips; empty where the kit
	/// has no crowd voice bank.
	/// </summary>
	internal (string Clip, float Volume)[][] Moans( string mod )
	{
		var bank = ZombieVoice.Bank( mod );
		var requests = Requests( bank );
		return new[] { false, true }.Select( chasing => ZombieVoice.Moans( requests, chasing )
			.Select( r => (ClipPath( bank, r.Clip ), r.Volume / 100f) ).ToArray() ).ToArray();
	}

	internal bool HasEntry( string path ) => _index.ContainsKey( path );

	internal byte[] ReadEntry( string path )
	{
		if ( !_index.TryGetValue( path, out var e ) ) return null;
		using var s = _fs.OpenRead( e.Archive, FileMode.Open );
		return ArcArchive.ReadEntry( s, e.Entry );
	}

	internal byte[] ReadLoose( string rel ) => _fs.ReadAllBytes( rel ).ToArray();

	byte[] ReadLooseHead( string rel, int max )
	{
		using var s = _fs.OpenRead( rel, FileMode.Open );
		var buffer = new byte[max];
		var n = s.ReadAtLeast( buffer, max, throwOnEndOfStream: false );
		return buffer[..n];
	}

	internal ModFile Mod( string path ) => _mods.Get( path, () =>
	{
		var data = ReadEntry( path );
		return data is null ? null : ModFile.Read( data, System.IO.Path.GetFileNameWithoutExtension( path ) );
	}, Warn );

	internal StageGeometry Geometry( string path ) => _geometry.Get( path, () =>
		Mod( path ) is { } mod ? StageMesh.Build( mod, StageMaterials.AppliesTo( path ) ? HiddenParts( path ) : null ) : null, Warn );

	readonly Dictionary<string, double> _brightness = new( StringComparer.Ordinal );

	/// <summary>A texture's mean brightness, decoded once (the resolver asks it of day lightmaps).</summary>
	double Brightness( string key )
	{
		lock ( _brightness )
			if ( _brightness.TryGetValue( key, out var cached ) ) return cached;
		double b = 0;
		try { if ( ReadEntry( key ) is { } data ) b = DeadRising.Formats.Textures.TexFile.MeanBrightness( DeadRising.Formats.Textures.TexFile.Read( data, key ) ); }
		catch ( Exception e ) { Log.Warning( $"{key}: {e.Message}" ); }
		lock ( _brightness ) _brightness[key] = b;
		return b;
	}

	readonly Dictionary<string, IReadOnlySet<int>> _hiddenParts = new( StringComparer.Ordinal );

	/// <summary>The parts a stage model's area hides in its base schedule (scroll/stage1/s136/… → s136's schedule).</summary>
	IReadOnlySet<int> HiddenParts( string stagePath )
	{
		var segments = stagePath.Split( '/' );
		if ( segments.Length < 4 ) return null;
		var area = segments[2];
		lock ( _hiddenParts )
		{
			if ( _hiddenParts.TryGetValue( area, out var cached ) ) return cached;
			IReadOnlySet<int> hidden = null;
			try
			{
				if ( ReadEntry( StageSchedule.FileFor( area ) ) is { } data )
					hidden = StageSchedule.HiddenParts( System.Text.Encoding.UTF8.GetString( data ) );
			}
			catch ( Exception e ) { Log.Warning( $"{StageSchedule.FileFor( area )}: {e.Message}" ); }
			if ( hidden is { Count: > 0 } ) Log.Info( $"{area}: its schedule hides parts {string.Join( ", ", hidden.Order() )}" );
			return _hiddenParts[area] = hidden;
		}
	}

	/// <summary>Lets go of a model's decoded data once it's built: the whole mall doesn't fit in memory decoded.</summary>
	internal void Release( string path )
	{
		_mods.Remove( path );
		_geometry.Remove( path );
	}

	internal PcmClip Clip( string bank, bool archived, int number )
	{
		var suffix = $"_{number:D3}";
		return Bank( bank, archived )?.FirstOrDefault( c => c.Name.EndsWith( suffix, StringComparison.Ordinal ) );
	}

	IReadOnlyList<PcmClip> Bank( string bank, bool archived ) => _banks.Get( bank, () =>
	{
		var data = archived ? ReadEntry( bank ) : ReadLoose( bank );
		if ( data is null || !SndlBank.IsSndl( data ) ) throw new InvalidDataException( "not an SNDL sound bank" );
		return SndlBank.Decode( data, System.IO.Path.GetFileNameWithoutExtension( bank ) );
	}, Warn );

	void Warn( string key, Exception e ) => Log.Warning( $"{key}: {e.Message}" );

	/// <summary>
	/// A stage material on the mount shader: the game's colour texture times its baked lightmap. Null for parts the
	/// game doesn't draw as surfaces (no colour texture). Falls back to s&box's standard shader, colour only, when
	/// the mount shader isn't available.
	/// </summary>
	internal Material MaterialFor( ModFile mod, string modPath, int index, bool hasUv2 )
	{
		var key = $"{modPath}/{index}/{(hasUv2 ? 2 : 1)}";
		lock ( _materials )
			if ( _materials.TryGetValue( key, out var cached ) ) return cached;

		var def = index >= 0 && index < mod.Materials.Count ? mod.Materials[index] : null;
		if ( !StageMaterials.AppliesTo( modPath ) )
		{
			// Props, characters and effects: s&box's lit standard shader with the colour texture. Untextured materials
			// (the second copy of each part an object model carries) aren't drawn.
			Material plain = null;
			if ( def is not null && StageMaterials.ObjectColor( def, modPath, _textures ) is { } texPath )
			{
				plain = Material.Create( $"{modPath}/{index}.vmat", "complex", true );
				if ( Texture.Load( TexturePath( texPath ), false ) is { IsError: false } tex )
					plain.Set( "Color", tex );
				// Every texture the shader samples gets a value: left unset, the normal/roughness and occlusion slots
				// came out as a dark checker across props.
				plain.Set( "Normal", FlatNormal.Value );
				plain.Set( "AmbientOcclusion", Texture.White );
				switch ( StageMaterials.ObjectMode( def ) )
				{
					case MaterialMode.Translucent: plain.SetFeature( "F_TRANSLUCENT", 1 ); break;
					case MaterialMode.AlphaTest:   // leaves and other cut-out cards, seen from both sides
						plain.SetFeature( "F_ALPHA_TEST", 1 );
						plain.SetFeature( "F_RENDER_BACKFACES", 1 );
						break;
				}
			}
			lock ( _materials ) _materials[key] = plain;
			return plain;
		}

		var stage = def is null ? null : StageMaterials.Describe( def, modPath, _textures );
		Material material = null;
		if ( stage is not null && stage.Mode != MaterialMode.Hidden )
		{
			var color = Texture.Load( TexturePath( stage.Color ), false ) is { IsError: false } c ? c : null;
			if ( ShaderAvailable() )
			{
				material = Material.Create( $"{modPath}/{index}.vmat", ShaderPath, true );
				if ( color is not null ) material.Set( "Color", color );
				var lightmap = hasUv2 && stage.Lightmap is not null && Texture.Load( TexturePath( stage.Lightmap ), false ) is { IsError: false } l ? l : null;
				material.Set( "Lightmap", lightmap ?? Texture.White );
				var scale = StageMaterials.ScaleFor( stage, lightmapApplied: lightmap is not null );   // colour only without a lightmap
				material.Set( "LightmapScale", new Vector3( scale.X, scale.Y, scale.Z ) );
				var mask = stage.Mask is not null && Texture.Load( TexturePath( stage.Mask ), false ) is { IsError: false } m ? m : null;
				material.Set( "Mask", mask ?? Texture.White );
				material.Set( "Sheen", mask is not null ? stage.Sheen : 0f );
				if ( stage.Mode == MaterialMode.Translucent ) material.SetFeature( "F_USE_TRANSLUCENT", 1 );
				else if ( stage.Mode == MaterialMode.AlphaTest ) material.SetFeature( "F_USE_ALPHA_TEST", 1 );
			}
			else
			{
				material = Material.Create( $"{modPath}/{index}.vmat", "complex", true );
				if ( color is not null ) material.Set( "Color", color );
			}
		}
		lock ( _materials ) _materials[key] = material;
		return material;
	}

	bool ShaderAvailable()
	{
		lock ( _materials )
		{
			if ( _shaderFound is { } known ) return known;
			bool found;
			try
			{
				// Shader.Load hands back a usable-looking shader even when no compiled file exists, and materials made
				// from it draw nothing; only the compiled file says the shader is really there.
				found = FileSystem.Mounted.FileExists( ShaderPath + "_c" ) && Shader.Load( ShaderPath ) is { } s && !s.IsError;
			}
			catch ( Exception e )
			{
				Log.Warning( $"Dead Rising: loading {ShaderPath} failed: {e.Message}" );
				found = false;
			}
			if ( !found ) Log.Warning( $"Dead Rising: {ShaderPath} not found (run tools/install.sh); stage surfaces use the standard shader without the game's lighting" );
			_shaderFound = found;
			return found;
		}
	}
}
