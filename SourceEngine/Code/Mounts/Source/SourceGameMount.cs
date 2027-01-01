using System;

namespace Source1;

public abstract partial class SourceGameMount : BaseGameMount
{
	public abstract long AppId { get; }
	public override long? SteamAppId => AppId;
	public virtual GameRules GameRules { get; } = new();
	internal virtual float ViewModelFov => ViewModel.DefaultFieldOfView;
	protected internal virtual ViewModelMotion.Settings ViewModelMovement => ViewModelMotion.Settings.Default;
	internal virtual bool IncludeModelMesh( string path, MdlFile model, int material ) => true;
	internal virtual bool HasVtxTopology => false;
	internal virtual bool HasMixedVtxLayouts => false;
	internal virtual void ConfigureSequenceEvents( SourceModelSequenceData[] sequences ) { }
	protected abstract string ContentDirectory { get; }
	internal virtual void PlayNpcEvent( Sandbox.Npcs.BaseNpc npc, SourceModelSequenceData sequence, SourceModelSequenceData.Event evt, AnimationPlayer player ) { }

	protected internal virtual string[] VoicePatterns( string prefix, VoiceLine line ) => [];
	protected internal virtual string FallbackCubemap => null;

	private FileIndex index = new();
	private IEnumerable<ContentSource> contentSources;
	private readonly object indexLock = new();

	private protected readonly record struct ResourceFactory( ResourceType Type, Func<string, Sandbox.Mounting.ResourceLoader> Create );

	private protected static readonly Dictionary<string, ResourceFactory> FileTypes = new( StringComparer.OrdinalIgnoreCase )
	{
		{ ".bsp", new( ResourceType.Scene, static path => new MapLoader( path ) ) },
		{ ".mdl", new( ResourceType.Model, static path => new ModelLoader( path ) ) },
		{ ".vmt", new( ResourceType.Material, static path => new MaterialLoader( path ) ) },
		{ ".vtf", new( ResourceType.Texture, static path => new TextureLoader( path ) ) },
		{ ".png", new( ResourceType.Texture, static path => new PngTextureLoader( path ) ) },
		{ ".raw", new( ResourceType.Texture, static path => new SourceColorLookupLoader( path ) ) },
		{ ".wav", new( ResourceType.Sound, static path => new SourceSoundLoader( path ) ) },
		{ ".mp3", new( ResourceType.Sound, static path => new SourceSoundLoader( path ) ) },
		{ ".ogg", new( ResourceType.Sound, static path => new SourceSoundLoader( path ) ) }
	};

	/// <summary>Resource loaders by file extension.</summary>
	private protected virtual Dictionary<string, ResourceFactory> ResourceTypes => FileTypes;

	/// <summary>Respawn content (Titanfall) embeds model geometry in the .mdl and has no Source map paks or skyboxes.</summary>
	private protected virtual bool IsRespawn => false;

	/// <summary>A material for a name with no VMT, from engine-specific storage (Titanfall's RPaks).</summary>
	internal virtual Material LoadExternalMaterial( string name ) => null;
	/// <summary>Called on the thread reading a model, ahead of its build on the main thread, to load what its materials need.</summary>
	internal virtual void PrepareMaterials( MdlFile mdl ) { }

	/// <summary>Build parameters for the resolved shader. Copy the selected VMT values before changing them.</summary>
	internal virtual VmtParameters MaterialParameters( string path, string shader, IReadOnlyDictionary<string, string> values )
		=> new( values, path );

	protected override void Initialize( InitializeContext context )
	{
		ReplaceIndex( new FileIndex() );
		IsInstalled = false;
		contentSources = FindContent( context );
		// Finding the installation must not open every archive and map in it. The sources
		// describe where to look; their files are indexed only when this mount is used.
		IsInstalled = contentSources is not null && (!contentSources.TryGetNonEnumeratedCount( out var count ) || count > 0);
	}

	private protected virtual IEnumerable<ContentSource> FindContent( InitializeContext context ) =>
		context.GetFileSystem( AppId ) is { } fs ? ScanContent( fs ) : null;

	/// <summary>Mount-relative fallback paths. A real file visible to the map always takes precedence.</summary>
	internal virtual IEnumerable<(string Path, string Target)> ContentAliases => [];

	internal void IndexContent( BaseFileSystem fs ) => IsInstalled = IndexContent( ScanContent( fs ) );

	private bool IndexContent( IEnumerable<ContentSource> sources, SourceIndexCache cache = null )
	{
		var next = new FileIndex( ResourceTypes ) { MapFormat = CreateMapFormat() };
		try
		{
			IndexSources( next, sources );
			if ( !IsRespawn )
				IndexMapPaks( next, cache );
			IndexContentAliases( next );
			if ( !IsRespawn )
				next.RemoveUnavailableModels();
			var foundResources = next.Resources.Count > 0;
			ReplaceIndex( next );
			next = null;
			return foundResources;
		}
		finally
		{
			next?.Dispose();
		}
	}

	private void IndexContentAliases( FileIndex files )
	{
		foreach ( var (path, target) in ContentAliases )
		{
			if ( files.Files.ContainsKey( path ) ) continue;

			// Resolve packed targets in their own scope before adding the mount-wide fallback.
			foreach ( var root in files.MapPaks.Keys )
			{
				if ( files.Files.TryGetValue( root + target, out var packed ) && FindContentFile( files, path, root ) is null )
					files.Add( root + path, packed );
			}

			if ( files.Files.TryGetValue( target, out var file ) )
				files.Add( path, file );
		}
	}

	private void ReplaceIndex( FileIndex next )
	{
		FileIndex previous;
		lock ( indexLock )
		{
			previous = index;
			index = next;
		}
		previous.Dispose();
	}

	private FileIndex AcquireIndex()
	{
		lock ( indexLock )
		{
			index.Retain();
			return index;
		}
	}

	protected override void Shutdown()
	{
		ReplaceIndex( new FileIndex() );
		lock ( animations ) animations.Clear();
	}

	protected override Task Mount( MountContext context )
	{
		var cache = new SourceIndexCache( Ident );
		if ( IsInstalled && index.Resources.Count == 0 && contentSources is not null )
			IndexContent( contentSources, cache );

		using var current = AcquireIndex();
		foreach ( var error in current.Errors )
			context.AddError( error );
		if ( current.Resources.Count == 0 )
		{
			context.AddError( $"No supported {Title} resources were found." );
			return Task.CompletedTask;
		}

		foreach ( var resource in current.Resources )
		{
			context.Add( resource.Factory.Type, resource.Path, resource.Factory.Create( resource.Path ) );
			if ( resource.Factory.Type == ResourceType.Scene && !IsRespawn )
			{
				context.Add( ResourceType.Scene, $"{resource.Path}_skybox", new MapLoader( resource.Path, skybox: true ) );
				context.Add( ResourceType.Texture, $"{resource.Path}_grading.vtex", new MapColorLookupLoader( resource.Path ) );
			}
			else if ( resource.Factory.Type == ResourceType.Scene )
				context.Add( ResourceType.Scene, $"{resource.Path}_skybox", new RespawnMapLoader( resource.Path, skybox: true ) { Flags = ResourceFlags.DeveloperOnly } );
		}

		PlayerStarts = CommonPlayerStarts.Concat( PlayerStartClasses ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		MountDecals( context, current );
		MountSoundscapes( context, current );
		MountSoundEvents( context, current );
		ReadWeaponScripts( context, current );
		MountGameSounds( context, current.Weapons.Values.SelectMany( x => x ).Distinct() );
		MountSpeech( context, current );
		MountParticles( context, current, cache );
		MountWeaponHolds( context );
		MountEntities( context, current );
		try
		{
			MountSurfaces( context, current );
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			current.Surfaces.Clear();
			Log.Trace( $"{Title}: Source surfaces were not mounted: {e.Message}" );
			context.AddError( $"Source surfaces were not mounted: {e.Message}" );
		}

		cache.Save();
		IsMounted = true;
		return Task.CompletedTask;
	}

	void MountWeaponHolds( MountContext context )
	{
		var loaderType = Game.TypeLibrary.GetType( typeof( WeaponHoldPoseBuilder<> ) ).MakeGenericType( [GetType()] );
		foreach ( var builder in Game.TypeLibrary.GetTypes( loaderType ) )
		{
			if ( builder.GetAttribute<WeaponHoldPoseAttribute>() is not { } holds ) continue;
			foreach ( var name in holds.Names )
			{
				var path = $"animations/holds/{name}.ag";
				if ( GetByPath( $"mount://{Ident}/{path}" ) is { } existing )
				{
					Log.Warning( $"Cannot register weapon hold pose {builder.Name}: {existing.Path} is already registered." );
					continue;
				}
				context.Add( ResourceType.AnimationGraph, path, builder.Create<Sandbox.Mounting.ResourceLoader>() );
			}
		}
	}

	internal string GetContentPath( string path, string contentRoot = "" ) =>
		FindContentFile( index, path, contentRoot ) is { } filename ? $"mount://{Ident}/{filename}" : null;

}
