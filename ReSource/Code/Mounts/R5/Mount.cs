using System;

namespace Respawn.R5;

/// <summary>
/// Apex Legends. All content lives in Respawn's Oodle-compressed RPak v8 archives (paks/Win64) and StarPaks:
/// models are RMDL (studiohdr v16–v21) + VG rev4 with arig/aseq/asqd animations, maps are rBSP v52/v54 wrapped in
/// per-map RPaks, materials/textures are matl v15–v23 + msnp v1 + txtr v8–v10, and audio uses Miles Sound System 10
/// (audio/ship/general.mbnk v28–v50 + .mstr).
/// </summary>
public sealed class ApexMount : RespawnGameMount
{
	protected override string ContentDirectory => ".";
	public override string Ident => "r5";
	public override string Title => "Apex Legends";
	public override long AppId => 1172470;

	private protected override bool IsRespawn => true;

	internal override ViewModel AddWeaponViewModel( GameObject root ) => root.AddComponent<ApexViewModel>();
	internal override bool DrawMuzzleFlash( string type, GameObject attachment, bool firstPerson, float scale )
	{
		var weapon = attachment.GetComponentInParent<ApexFirearm>( true )
			?? attachment.GetComponentInParent<WeaponWorldModel>( true )?.Weapon as ApexFirearm;
		return ApexEffects.SpawnMuzzleFlash( attachment, firstPerson, scale, weapon?.AmmoTheme ?? ApexAmmoTheme.Light );
	}
	internal override ShellEjection ReadBrassEvent( SourceModelSequenceData.Event e ) =>
		e.Name == "AE_CL_VSCRIPT_CALLBACK" && e.Options == "shell_eject" ? ShellEjection.Default : null;

	private BaseFileSystem _fileSystem;
	private Lazy<ApexMilesBank> _miles = new( () => null );

	internal ApexAssets Assets { get; private set; }
	internal ApexMilesBank Miles => _miles.Value;

	protected override void Initialize( InitializeContext context )
	{
		IsInstalled = false;
		Assets = null;
		_miles = new Lazy<ApexMilesBank>( () => null );
		_fileSystem = null;

		if ( context.GetFileSystem( AppId ) is not { } fs )
			return;

		if ( !fs.FileExists( "paks/Win64/common.rpak" ) && !fs.FileExists( "paks/Win64/common_mp.rpak" ) )
			return;

		_fileSystem = fs;
		IsInstalled = true;
	}

	protected override Task Mount( MountContext context )
	{
		if ( _fileSystem is null )
		{
			context.AddError( "Apex Legends installation was not found." );
			return Task.CompletedTask;
		}

		Assets = new ApexAssets( _fileSystem );
		ApexMilesBank bank = null;
		try
		{
			bank = ApexMilesBank.Open( _fileSystem, "audio/ship" );
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Trace( $"Apex Legends sounds were not mounted: {e.Message}" );
		}
		_miles = new Lazy<ApexMilesBank>( () => bank );

		foreach ( var map in Assets.MapNames )
		{
			context.Add( ResourceType.Scene, $"maps/{map}.bsp", new ApexMapLoader( map ) );
			context.Add( ResourceType.Scene, $"maps/{map}.bsp_skybox", new ApexMapLoader( map, skybox: true ) { Flags = ResourceFlags.DeveloperOnly } );
		}

		var registeredModels = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var modelPath in Assets.ModelPaths )
		{
			if ( ApexAssets.IsBlacklistedModelPath( modelPath ) || !registeredModels.Add( modelPath ) )
				continue;
			context.Add( ResourceType.Model, modelPath, new ApexModelLoader( modelPath ) );
		}
		foreach ( var modelPath in Assets.MapModelPaths )
		{
			if ( ApexAssets.IsBlacklistedModelPath( modelPath ) || !registeredModels.Add( modelPath ) )
				continue;
			context.Add( ResourceType.Model, modelPath, new ApexModelLoader( modelPath ) );
		}

		var entityCount = MountApexEntities( context );

		// Persist startup weapon metadata cache, free temporary non-core RPaks, and warm core weapon/UI RPaks off-thread.
		Assets.FinishMountBootstrap();
		Assets.StartBackgroundWarmup();

		if ( Assets.MapNames.Count == 0 && registeredModels.Count == 0 )
		{
			context.AddError( "No supported Apex Legends resources were found." );
			return Task.CompletedTask;
		}

		Log.Info( $"Apex Legends: mounted {Assets.MapNames.Count} maps, {registeredModels.Count:N0} models ({Assets.MapModelPaths.Count:N0} from map RPaks), {entityCount} prefabs" );
		IsMounted = true;
		return Task.CompletedTask;
	}

	private int MountApexEntities( MountContext context )
	{
		var count = 0;
		bool HasModel( string path ) => Assets is not null && Assets.TryGetModelGuid( path, out _ );
		foreach ( var entity in Entities.Available( Ident, HasModel, [] ) )
		{
			var loader = new PrefabLoader( entity );
			if ( entity.Tag is { } tag )
				loader.Tags.Add( tag );
			context.Add( ResourceType.PrefabFile, entity.RelativePath, loader );
			count++;
			if ( entity.Kind != EntityKind.Weapon ) continue;

			// Also offer a world pickup through the Items tab, independent of direct equip.
			var pickup = entity with
			{
				Kind = EntityKind.Pickup,
				Name = $"spawn_{entity.Name}",
				Title = $"{entity.Title} Pickup",
				Build = p => p.Root.AddComponent<ApexWeaponSpawn>().WeaponName = entity.Name
			};
			var spawnLoader = new PrefabLoader( pickup );
			spawnLoader.Tags.Add( pickup.Tag );
			context.Add( ResourceType.PrefabFile, pickup.RelativePath, spawnLoader );
			count++;
		}
		return count;
	}

	protected override void Shutdown()
	{
		base.Shutdown();
		Assets?.Shutdown();
		Assets = null;
		_miles = new Lazy<ApexMilesBank>( () => null );
	}
}
