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
		_textures = new TextureResolver( _index.Keys );

		foreach ( var path in _index.Keys )
		{
			if ( path.EndsWith( ".tex", StringComparison.Ordinal ) )
				context.Add( ResourceType.Texture, path, new TextureLoader( path ) );
			else if ( path.EndsWith( ".mod", StringComparison.Ordinal ) )
				context.Add( ResourceType.Model, path, new ModelLoader( path ) );
		}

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
		foreach ( var area in areas )
			context.Add( ResourceType.Scene, $"scenes/{area.Stage}/{area.Id}.scene", new AreaSceneLoader( [area], area.Id ) );
		// One whole section per stage (hall, shops and upper floors together). Like the game, the mall is never
		// loaded whole: all of it at once is more than s&box can hold, and sections are reached through doorways.
		foreach ( var section in MallAreas.Sections( areas ) )
			context.Add( ResourceType.Scene, $"scenes/{section.Stage}.scene", new AreaSceneLoader( section.Areas, section.Stage ) );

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

	/// <summary>Every area with stage models; doors to any other (story-only) area are left out.</summary>
	internal IReadOnlySet<string> AreaIds { get; private set; } = new HashSet<string>();

	internal string MountPath( string path ) => $"mount://{Ident}/{path}";

	/// <summary>The engine serves a registered path with its resource extension appended (x.mod → x.mod.vmdl).</summary>
	internal string ModelPath( string modPath ) => MountPath( modPath ) + ".vmdl";

	internal string TexturePath( string texPath ) => MountPath( texPath ) + ".vtex";

	/// <summary>A 1×1 flat normal in the shader's hemi-octahedral packing (0.5 in green and alpha), fairly rough.</summary>
	static readonly Lazy<Texture> FlatNormal = new( () =>
		Texture.Create( 1, 1, ImageFormat.RGBA8888 ).WithName( "deadrising/flat_normal" ).WithData( new byte[] { 200, 128, 200, 128 } ).Finish() );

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
		Mod( path ) is { } mod ? StageMesh.Build( mod ) : null, Warn );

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
