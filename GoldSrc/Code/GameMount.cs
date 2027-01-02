using System;

namespace GoldSrc;

/// <summary>
/// Shared resource registration for GoldSrc games.
/// </summary>
public abstract partial class GameMount : BaseGameMount
{
	public abstract long AppId { get; }

	public override long? SteamAppId => AppId;

	public abstract IReadOnlyList<string> GameDirs { get; }
	internal virtual Maps.UseType ConfigureRelay( Maps.Relay relay, Bsp.Entity entity ) => entity.GetInt( "triggerstate" ) switch
	{
		0 => Maps.UseType.Off,
		2 => Maps.UseType.Toggle,
		_ => Maps.UseType.On
	};

	internal virtual bool UseOverviewThumbnails => true;
	internal virtual Maps.BspSceneLoader CreateMapLoader( string path ) => new Maps.MapLoader( path );
	internal virtual string PushableSlideSample => null;
	internal virtual IReadOnlyList<string> CdTracks => [];
	internal virtual IReadOnlyList<string> SpeakerPresets => [];
	internal virtual bool UseModelHull( string path ) => false;
	internal virtual bool BuildRagdoll( string path, ModelBuilder builder, Mdl.Bone[] bones, Transform[] poses ) => false;
	internal virtual string BaseGame => null;
	internal bool Supports( string game ) => game == Ident || game == BaseGame;
	internal virtual void MountGameEntities( MountContext context, GameplayModels models ) { }
	internal virtual string BreakableDropPath( int index ) => null;
	internal virtual void ApplySoundCaptions( SoundFile sound, string path ) { }
	internal virtual bool TrySpawnPointEntity( Maps.MapBuilder map, Bsp.BspFile bsp, Bsp.Entity entity ) =>
		entity.ClassName.StartsWith( "weapon_", StringComparison.Ordinal ) ? TrySpawnWeapon( map, entity, entity.ClassName ) :
		entity.ClassName.StartsWith( "monster_", StringComparison.Ordinal ) && TrySpawnNpc( map, bsp, entity );
	internal virtual Maps.MapEntity CreateVolumeEntity( Bsp.Entity entity, BBox bounds, Bsp.BspFile bsp ) => null;
	internal virtual Maps.MapEntity CreateBrushEntity( Maps.MapBuilder map, GameObject brush, Bsp.Entity entity ) => null;
	internal virtual Maps.MapEntity CreatePointEntity( Bsp.Entity entity ) => null;
	internal virtual void ConfigurePush( Maps.PushTrigger trigger ) { }
	internal virtual void ShowExplosionBurst( Vector3 origin ) { }
	internal virtual void ConfigureLadder( GameObject ladder ) { }
	internal virtual void ConfigureWater( GameObject world ) { }
	internal virtual void ConfigurePlayerStarts( List<SpawnPoint> starts, Bsp.BspFile bsp ) { }
	internal virtual bool IsPlayerStart( string name ) => false;
	internal virtual string WeaponSequence( HalfLife.StudioWeapon weapon, string name ) => name;
	internal virtual string GetWeaponHudManifest( string className ) => className;

	internal BaseFileSystem FileSystem { get; private set; }

	NpcAudio _npcAudio;
	internal NpcAudio NpcAudio => IsMounted ? _npcAudio ??= new( this ) : GoldSrc.NpcAudio.Empty;

	protected override void Shutdown()
	{
		_sprites.Clear();
		_indexedSpriteFrames.Clear();
		_trailMaterials.Clear();
		_indexedSprites.Clear();
		_npcAudio = null;
		wads.Clear();
		_decalWads.Clear();
		base.Shutdown();
	}

	internal virtual Texture ResolveStudioTexture( in Mdl.TextureData texture ) => null;
	internal virtual Stream OpenContent( string path ) => FileSystem.OpenRead( path );

	internal virtual IEnumerable<string> EnumerateContent( string dir )
	{
		if ( !FileSystem.DirectoryExists( dir ) ) yield break;
		foreach ( var relative in FileSystem.FindFile( dir, "*.*", true ) )
			yield return $"{dir}/{relative.Replace( '\\', '/' )}";
	}

	internal virtual Wad OpenWad( string path )
	{
		var wad = new Wad();
		wad.LoadWadFile( FileSystem, path );
		return wad;
	}

	internal virtual void MountActors( MountContext context, NpcRegistry registry ) { }
	internal virtual string ReadText( string path ) => FileSystem.ReadAllText( path );
	internal virtual bool HasContent( string path ) => FileSystem.FileExists( path );
	internal virtual byte[] ReadContent( string path ) => FileSystem.ReadAllBytes( path ).ToArray();

	private readonly Dictionary<string, Wad> wads = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Every WAD3 found in the mounted game directories, keyed by file name without extension.
	/// Maps reference these by name in their worldspawn "wad" key.
	/// </summary>
	public IReadOnlyDictionary<string, Wad> Wads => wads;

	/// <summary>
	/// Resolve a game relative path (like "gfx/env/desertup.tga") against the mounted game
	/// directories, in priority order, so HD content wins over the base game.
	/// </summary>
	public string FindFile( string relativePath )
	{
		if ( FileSystem is null || GameDirs is null )
			return null;

		foreach ( var dir in GameDirs )
		{
			var path = Path.Combine( dir, relativePath ).Replace( '\\', '/' );
			if ( HasContent( path ) )
				return path;
		}

		return FindFallbackFile( relativePath );
	}

	protected virtual string FindFallbackFile( string relativePath ) => null;

	/// <summary>
	/// Resolve the game-relative path for building "mount://" resource paths.
	/// </summary>
	public string FindMountPath( string relativePath ) => FindFile( relativePath );

	protected override void Initialize( InitializeContext context )
	{
		FileSystem = context.GetFileSystem( AppId );
		IsInstalled = FileSystem is not null;
	}

	protected override Task Mount( MountContext context )
	{
		if ( FileSystem is null || GameDirs is null || GameDirs.Count == 0 )
			return Task.CompletedTask;

		wads.Clear();
		_sprites.Clear();
		var registry = new NpcRegistry( this );
		MountActors( context, registry );
		var weapons = Game.TypeLibrary.GetTypesWithAttribute<HalfLife.WeaponPickupAttribute>( false )
			.Where( x => Supports( x.Attribute.Mount ) ).ToArray();
		var viewModels = weapons.SelectMany( x => x.Attribute.ViewModelPaths ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		var gameplayModels = new GameplayModels();
		var models = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var dir in GameDirs )
		{
			models.Clear();
			foreach ( var path in EnumerateContent( dir ) )
			{
				var ext = Path.GetExtension( path.AsSpan() );
				if ( ext.IsEmpty ) continue;

				if ( ext.Equals( ".wad", StringComparison.OrdinalIgnoreCase ) )
				{
					try
					{
						var wad = OpenWad( path );
						if ( wad?.Header?.Magic != "WAD3" ) continue;
						var wadName = Path.GetFileNameWithoutExtension( path );

						wads.TryAdd( wadName, wad );

						foreach ( var lump in wad.Lumps )
						{
							if ( lump.Type != 67 ) continue;

							var texture = new WadTextureLoader( wad, lump.Name, wadName.Equals( "decals", System.StringComparison.OrdinalIgnoreCase ) );
							context.Add( ResourceType.Texture, $"{dir}/textures/{wadName}/{lump.Name}", texture );
							context.Add( ResourceType.Material, $"{dir}/materials/{wadName}/{lump.Name}", new MaterialLoader( texture.Path, lump.Name ) );
						}
					}
					catch ( System.Exception ex )
					{
						Log.Trace( $"Failed to load WAD {path}: {ex.Message}" );
					}

					continue;
				}

				if ( ext.Equals( ".mdl", StringComparison.OrdinalIgnoreCase ) )
				{
					models.Add( path );
				}
				else if ( ext.Equals( ".wav", StringComparison.OrdinalIgnoreCase ) )
				{
					context.Add( ResourceType.Sound, path, new WavSoundLoader( path ) );
				}
				else if ( ext.Equals( ".mp3", StringComparison.OrdinalIgnoreCase ) && path.AsSpan( dir.Length + 1 ).StartsWith( "media/", StringComparison.OrdinalIgnoreCase ) )
				{
					context.Add( ResourceType.Sound, path, new MusicLoader( path ) );
				}
				else if ( ext.Equals( ".spr", StringComparison.OrdinalIgnoreCase ) )
				{
					MountSprite( context, path );
				}
				else if ( ext.Equals( ".bsp", StringComparison.OrdinalIgnoreCase ) )
				{
					context.Add( ResourceType.Scene, path, CreateMapLoader( path ) );
				}
			}

			var original = !dir.EndsWith( "_hd", StringComparison.OrdinalIgnoreCase );
			foreach ( var path in models )
			{
				if ( IsModelCompanion( models, path ) ) continue;
				var modelPath = path[(dir.Length + 1)..];
				var hitgroupMaterial = registry.HitgroupMaterial( modelPath );
				var animated = hitgroupMaterial is not null || viewModels.Contains( modelPath );
				context.Add( ResourceType.Model, path, new ModelLoader( path, animated, hitgroupMaterial ) );
				gameplayModels.Add( modelPath, path, original );
			}
		}

		MountSurfaces( context );
		MountDecals( context );
		registry.Mount( context, gameplayModels );
		MountWeapons( context, gameplayModels, weapons );
		MountGameEntities( context, gameplayModels );

		IsMounted = true;
		return Task.CompletedTask;
	}

	// Studio stores textures in nameT.mdl and animation groups in name01.mdl beside name.mdl.
	internal virtual bool IsModelCompanion( HashSet<string> models, string path )
	{
		var stem = path.AsSpan( 0, path.Length - 4 );
		if ( stem.EndsWith( "t", StringComparison.OrdinalIgnoreCase ) )
			return models.Contains( $"{stem[..^1]}.mdl" );

		return stem.Length > 2 && char.IsAsciiDigit( stem[^1] ) && char.IsAsciiDigit( stem[^2] )
			&& models.Contains( $"{stem[..^2]}.mdl" );
	}
}
