using System;
using System.Threading;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

public sealed class WarframeMount : BaseGameMount
{
	const long AppId = 230410;
	const string CacheFolder = "Cache.Windows";

	public override string Ident => "warframe";
	public override string Title => "Warframe";
	public override long? SteamAppId => AppId;

	BaseFileSystem _fileSystem;
	Lazy<PackagesBin> _packagesBin;
	Lazy<LanguageBin> _language;
	Lazy<VorbisHeaders> _vorbisHeaders;
	Lazy<NpcVoicePackages> _voices;

	/// <summary>The attacks of the melee weapons.</summary>
	internal MeleeLibrary Melee { get; private set; }

	/// <summary>The sounds that the game plays by name.</summary>
	internal SoundLibrary Sounds { get; private set; }

	/// <summary>The effects of the game.</summary>
	internal FxLibrary Effects { get; private set; }

	// Assets are split over a header, a body and full quality data.
	internal CachePackage ModelHeaders { get; private set; }
	internal CachePackage ModelBodies { get; private set; }
	internal CachePackage ModelDetails { get; private set; }
	internal CachePackage TextureHeaders { get; private set; }
	internal CachePackage TextureBodies { get; private set; }
	internal CachePackage TextureDetails { get; private set; }

	/// <summary>Material properties. These take a while to read, so they are loaded with the first model.</summary>
	internal PackagesBin PackagesBin => _packagesBin.Value;

	/// <summary>These come from the game's program, which is read with the first sound.</summary>
	internal VorbisHeaders VorbisHeaders => _vorbisHeaders.Value;

	/// <summary>What enemies say. Opened with the first enemy that talks.</summary>
	internal NpcVoicePackages Voices => _voices.Value;

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) ) return;
		_fileSystem = context.GetFileSystem( AppId );
		IsInstalled = _fileSystem is not null && _fileSystem.FileExists( $"{CacheFolder}/H.Misc.toc" );
	}

	protected override Task Mount( MountContext context )
	{
		ModelHeaders = OpenPackage( "H.Misc" );
		ModelBodies = OpenPackage( "B.Misc" );
		ModelDetails = OpenPackage( "F.Misc" );
		TextureHeaders = OpenPackage( "H.Texture" );
		TextureBodies = OpenPackage( "B.Texture" );
		TextureDetails = OpenPackage( "F.Texture" );
		_packagesBin = new( () => new PackagesBin( ModelHeaders.Read( "/Packages.bin" ) ) );
		_language = new( ReadLanguage );
		_vorbisHeaders = new( () => new VorbisHeaders( _fileSystem.ReadAllBytes( "Warframe.x64.exe" ) ) );
		_voices = new( () => new( x => _fileSystem.FileExists( $"{CacheFolder}/{x}.toc" ) && _fileSystem.FileExists( $"{CacheFolder}/{x}.cache" ) ? OpenPackage( x ) : null ) );
		Melee = new( this );
		Sounds = new( this );
		Effects = new( this );

		foreach ( var path in TextureHeaders.Paths )
			context.Add( ResourceType.Texture, path.TrimStart( '/' ), new TextureLoader( path ) );
		foreach ( var (path, type) in FindModelsAndSounds() )
		{
			if ( type == AssetType.Sound ) context.Add( ResourceType.Sound, path.TrimStart( '/' ), new SoundLoader( path ) );
			else context.Add( ResourceType.Model, path.TrimStart( '/' ), type == AssetType.SkinnedModel ? new SkinnedModelLoader( path ) : new ModelLoader( path ) );
		}

		WarframeWeapons.Register( context, this );
		Entities.Register( context, this );
		WarframeNpcs.Register( context, this );
		WarframeVehicles.Register( context, this );
		WarframeSuits.Register( context, this );

		IsMounted = true;
		return Task.CompletedTask;
	}

	protected override void Shutdown()
	{
		foreach ( var package in new[] { ModelHeaders, ModelBodies, ModelDetails, TextureHeaders, TextureBodies, TextureDetails } )
			package?.Dispose();
		if ( _voices?.IsValueCreated == true ) _voices.Value.Dispose();
		// These take up a lot of memory, and mounting again makes new ones.
		_packagesBin = null;
		_language = null;
		_vorbisHeaders = null;
		_voices = null;
		Melee = null;
		Sounds = null;
		Effects = null;
		base.Shutdown();
	}

	CachePackage OpenPackage( string name )
		=> new( _fileSystem.ReadAllBytes( $"{CacheFolder}/{name}.toc" ), _fileSystem.OpenRead( $"{CacheFolder}/{name}.cache" ) );

	/// <summary>
	/// Only the header tells static and skinned models from level geometry. There are over 130,000 to
	/// decompress, so workers help this thread.
	/// </summary>
	IEnumerable<(string Path, AssetType Type)> FindModelsAndSounds()
	{
		const int helpers = 7, filesPerTask = 4000;
		var paths = ModelHeaders.Paths.Where( x => x.EndsWith( ".fbx", StringComparison.Ordinal ) || x.EndsWith( ".wav", StringComparison.Ordinal ) ).ToArray();
		var types = new AssetType[paths.Length];
		int next = -1, unfinished = paths.Length;
		Exception failure = null;
		using var finished = new SemaphoreSlim( 0 );
		void Work( int most )
		{
			for ( int i; most-- > 0 && (i = Interlocked.Increment( ref next )) < paths.Length; )
			{
				try { types[i] = ReadType( paths[i] ); }
				catch ( Exception e ) { Interlocked.CompareExchange( ref failure, e, null ); }
				if ( Interlocked.Decrement( ref unfinished ) == 0 ) finished.Release();
			}
		}
		// Threads are shared, so a helper makes room for others now and then.
		void Help()
		{
			Work( filesPerTask );
			if ( Interlocked.Add( ref next, 0 ) < paths.Length - 1 ) _ = GameTask.RunInThreadAsync( Help );
		}
		if ( paths.Length == 0 ) return [];
		for ( int i = 0; i < helpers; i++ ) _ = GameTask.RunInThreadAsync( Help );
		Work( int.MaxValue );
		finished.Wait();
		if ( failure is not null ) throw failure;
		return paths.Zip( types ).Where( x => x.Second is AssetType.StaticModel or AssetType.SkinnedModel or AssetType.Sound );
	}

	AssetType ReadType( string path )
	{
		try
		{
			var reader = new AssetReader( ModelHeaders.Read( path ) );
			return AssetHeader.Read( ref reader ).Type;
		}
		catch ( InvalidDataException e )
		{
			Log.Warning( $"Skipping {path}: {e.Message}" );
			return default;
		}
	}

	/// <summary>Finds the text for one of the game's language tags, or null.</summary>
	internal string FindText( string tag ) => string.IsNullOrEmpty( tag ) ? null : _language.Value?.Find( tag );

	LanguageBin ReadLanguage()
	{
		const string package = "H.Misc_en";
		if ( !_fileSystem.FileExists( $"{CacheFolder}/{package}.toc" ) ) return null;
		try
		{
			using var texts = OpenPackage( package );
			var data = texts.Read( "/Languages.bin" );
			return data.Length > 0 ? new LanguageBin( data ) : null;
		}
		catch ( InvalidDataException e )
		{
			Log.Warning( $"Names fall back to English defaults, because the game's texts can't be read: {e.Message}" );
			return null;
		}
	}

	internal Texture LoadTexture( string path ) => Texture.Load( $"mount://{Ident}{path}.vtex", false );
}
