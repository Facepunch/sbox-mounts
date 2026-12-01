using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Skyrim Special Edition. Dawnguard, Hearthfire and Dragonborn ship inside the base archives.
/// </summary>
public sealed class SkyrimMount : CreationMount
{
	public override string Ident => "skyrimse";
	public override string Title => "The Elder Scrolls V: Skyrim Special Edition";
	protected override long AppId => 489830;

	/// <summary>
	/// The archives the game loads for itself, in load order. Creations (cc*.bsa) and the resource pack
	/// that supports them are left out on purpose.
	/// </summary>
	protected override IReadOnlyList<ArchiveSource> Archives =>
	[
		new( "Skyrim - Meshes0.bsa" ),
		new( "Skyrim - Meshes1.bsa" ),
		new( "Skyrim - Textures0.bsa" ),
		new( "Skyrim - Textures1.bsa" ),
		new( "Skyrim - Textures2.bsa" ),
		new( "Skyrim - Textures3.bsa" ),
		new( "Skyrim - Textures4.bsa" ),
		new( "Skyrim - Textures5.bsa" ),
		new( "Skyrim - Textures6.bsa" ),
		new( "Skyrim - Textures7.bsa" ),
		new( "Skyrim - Textures8.bsa" ),
		new( "Skyrim - Patch.bsa" ),
		new( "Skyrim - Animations.bsa", IsForActors ),
		new( "Skyrim - Interface.bsa", IsForActors ),
		new( "Skyrim - Sounds.bsa", IsEffect ),
	];

	protected override IReadOnlyList<string> Plugins => ["Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm"];

	/// <summary>Creation Club assets are also found inside the base archives.</summary>
	protected override bool IsExcluded( string path ) => path.StartsWith( "meshes/creationclub/" ) || path.StartsWith( "textures/creationclub/" );

	/// <summary>The base game reserves mostly empty cells for Creations to fill in.</summary>
	protected override bool IsExcludedCell( string editorId ) => editorId.StartsWith( "cc", StringComparison.OrdinalIgnoreCase );

	/// <summary>Placeholders that the game never shows.</summary>
	static bool IsExcludedActor( string editorId ) =>
		new[] { "cc", "AudioTemplate", "Test", "Dummy", "Player" }.Any( x => editorId.StartsWith( x, StringComparison.OrdinalIgnoreCase ) ) || editorId.Contains( "Dummy" );

	/// <summary>Only what actors need is wanted from the archives of everything else.</summary>
	static bool IsForActors( string path ) => path.EndsWith( ".hkx" ) || path.EndsWith( ".strings" );

	/// <summary>Only what weapons and doors sound like is wanted out of the game's sounds.</summary>
	static bool IsEffect( string path ) => path.StartsWith( "sound/fx/" ) && path.EndsWith( ".wav" );

	protected override string StringsPath( string plugin ) => $"strings/{plugin}_english.strings";

	SkyrimPlugins plugins;
	SkyrimWeapons weapons;

	/// <summary>The models of forms that have something on top.</summary>
	readonly Dictionary<uint, string> projected = [];

	protected override NifFormat CreateNifFormat() => new SkyrimNif();
	protected override LoadOrder OpenPlugins( IEnumerable<(string Name, Stream Stream)> files ) => plugins = new SkyrimPlugins( files );
	protected override CellLoader CreateCellLoader( InteriorCell cell ) => new SkyrimCellLoader( plugins, cell );
	protected internal override CellBuilder CreateCellBuilder() => new SkyrimCellBuilder( this, plugins );

	/// <summary>The game's plugins, or null if it's not mounted.</summary>
	internal SkyrimPlugins GamePlugins => plugins;

	/// <summary>Worldspaces that the game never goes to.</summary>
	protected override bool IsExcludedWorld( string editorId ) => editorId.Contains( "Test" ) || editorId is "FXLightWorldSpace";

	protected internal override string StartCellOf( string world ) => world switch
	{
		"Tamriel" => "Riverwood",
		"DLC2SolstheimWorld" => "DLC2RavenRock04",
		_ => null
	};

	protected internal override void AddWorldSurroundings( Worldspace world )
	{
		var sky = new GameObject( true, "Sky" ).AddComponent<SkyrimSky>( false );
		(sky.Mount, sky.World) = (Ident, world.EditorId);
		sky.Enabled = true;
	}

	protected internal override string LandSurfaceFor( string material ) => material switch
	{
		// The engine has none that are closer to snow and sand.
		"MaterialDirt" or "MaterialMud" or "MaterialAsh" or "MaterialGravel" or "MaterialSnow" or "MaterialSand" => "dirt",
		"MaterialGrass" => "grass",
		_ => "default"
	};

	private protected override MaterialDescription DescribeMaterial( SurfaceMaterial surface ) => SkyrimMaterials.Describe( this, (SkyrimMaterial)surface );

	/// <summary>
	/// The surface for a Havok material, which are hashes of names that don't come with the mesh.
	/// </summary>
	protected internal override string SurfaceFor( uint material ) => material switch
	{
		500811281 or 3070783559 or 365420259 or 1461712277 or 1803571212 or 732141076 or 790784366 => "wood",
		1288358971 or 2229413539 or 1305674443 or 1060167844 or 3969592277 or 2022742644 or 3708432437 or 3702389584
			or 3589100606 or 2742858142 or 3387452107 or 2617944780 or 3725505938 => "metal",
		3106094762 or 428587608 or 1486385281 or 2168343821 or 398949039 or 1560365355 => "dirt",
		1848600814 => "grass",
		3839073443 or 1286705471 or 3424720541 or 617099282 => "fabric",
		591247106 or 2974920155 => "flesh",
		3739830338 or 493553910 or 2025794648 or 873356572 => "glass",
		781661019 => "ceramic",
		1024582599 => "water",
		_ => "default" // stone, which is most of Skyrim
	};

	protected internal override BodySource ReadBody( string style ) =>
		SkyrimBody.Read( this, style, FilePaths.Where( x => x.StartsWith( "meshes/actors/character/behaviors/" ) && x.EndsWith( ".hkx" ) ).ToArray() );

	protected override void AddContent( MountContext context )
	{
		plugins.ReadActors( OpenStrings );
		plugins.ReadWeapons( OpenStrings );
		plugins.ReadDoors();
		weapons = new SkyrimWeapons( plugins, HasFile, IsExcludedActor );
		AddProjected( context );

		// Many share what they're made of.
		var found = new Dictionary<string, (ResourceType Type, ResourceLoader Loader)>();
		AddWeapons( found );
		AddDoorSounds( found );
		foreach ( var (path, (type, loader)) in found )
			context.Add( type, path, loader );

		var animations = FilePaths.Where( x => x.StartsWith( "meshes/actors/" ) && x.EndsWith( ".hkx" ) ).ToLookup( x => x[..x.LastIndexOf( '/' )] );
		var behaviors = FilePaths.Where( x => x.StartsWith( "meshes/actors/" ) && x.Contains( "/behaviors/" ) && x.EndsWith( ".hkx" ) ).ToLookup( ActorFolder );
		var clips = new Dictionary<(string, bool), SkyrimClips>();
		var swings = new Dictionary<string, SkyrimSwings>();
		var added = new HashSet<(string, uint)>();

		// Many are the same but for where they are or what they carry.
		foreach ( var form in plugins.Actors.Values.OrderBy( x => x.FormId ) )
		{
			if ( IsExcludedActor( form.EditorId ) || plugins.ResolveActor( form.FormId ) is not { Name.Length: > 0 } actor )
				continue;
			if ( !plugins.Races.TryGetValue( actor.Race, out var race ) || race.Skeletons[actor.IsFemale ? 1 : 0] is not { } skeleton || !HasFile( skeleton ) )
				continue;
			if ( !clips.TryGetValue( (skeleton, actor.IsFemale), out var set ) )
				clips[(skeleton, actor.IsFemale)] = set = new SkyrimClips( skeleton, actor.IsFemale, animations, HasFile );
			if ( set.Bones is null || set.Idle is null || !added.Add( (actor.Name, actor.Race) ) )
				continue;

			var name = actor.EditorId.ToLowerInvariant();
			var model = $"actors/{name}";
			var folder = ActorFolder( skeleton );
			if ( !swings.TryGetValue( folder, out var timing ) )
				swings[folder] = timing = new SkyrimSwings( ReadFile, behaviors[folder] );

			var (weapon, armed) = race.IsChild ? default : FindWeapon( actor, set );
			var ammo = weapon?.IsRanged == true ? weapons.Find( plugins.FindAmmo( actor, weapon.Type == SkyrimWeaponType.Crossbow ) ) : null;
			context.Add( ResourceType.Model, model, new SkyrimActorLoader( plugins, actor, race, skeleton, set, armed ) );
			var prefab = new SkyrimActorPrefab( plugins, actor, race, set, timing, skeleton, model )
			{
				Weapon = weapon,
				ArmedClips = armed,
				Ammo = ammo is null ? null : SkyrimWeapons.AmmoPath( ammo )
			};
			prefab.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, $"entities/npcs/{name}.prefab", prefab );
		}
	}

	/// <summary>
	/// The weapon that an actor fights with, and how it does that. Those that it can't shoot are left to others.
	/// </summary>
	(WeaponForm Weapon, SkyrimArmedClips Armed) FindWeapon( ActorForm actor, SkyrimClips clips ) => plugins.FindWeapons( actor )
		.Select( weapons.Find ).Where( x => x is not null )
		.Select( x => (Weapon: x, Armed: clips.FindArmed( x )) )
		.FirstOrDefault( x => !x.Weapon.IsRanged || x.Armed is not null );

	protected internal override string ModelPathOf( uint form ) => projected.GetValueOrDefault( form ) ?? base.ModelPathOf( form );

	/// <summary>
	/// The same model can be placed with and without something on top, depending on its form.
	/// </summary>
	void AddProjected( MountContext context )
	{
		var covers = new Dictionary<string, SkyrimMaterial>();
		foreach ( var (formId, (name, projection)) in plugins.ReadProjections() )
		{
			if ( !plugins.Models.TryGetValue( formId, out var form ) || form.IsMarker || form.Model is null || FindModelLoader( form.Model ) is null )
				continue;

			var top = projection;
			if ( projection.Cover is { } cover )
			{
				if ( !covers.TryGetValue( cover.Model, out var material ) )
					covers[cover.Model] = material = ReadCover( cover.Model );
				if ( material is null )
					continue;
				top = projection with { Cover = cover with { Material = material } };
			}

			var path = SkyrimProjectedLoader.ModelPath( form.Model, name );
			if ( FindModelLoader( path ) is null )
				AddModel( context, path, new SkyrimProjectedLoader( EntryOf( form.Model ), top ) { Flags = ResourceFlags.DeveloperOnly } );
			projected[formId] = path;
		}
	}

	/// <summary>The material of a model that's only there for that, or null if it has none.</summary>
	SkyrimMaterial ReadCover( string path )
	{
		if ( !HasFile( path ) )
			return null;

		try
		{
			var file = OpenNif( path );
			return new NifScene( file ).Shapes.Select( x => SkyrimMaterial.Read( file, x ) ).OfType<SkyrimMaterial>().FirstOrDefault( x => !x.IsEffect && !x.IsWater );
		}
		catch ( InvalidDataException ex )
		{
			Log.Trace( $"{path} can't be opened: {ex.Message}" );
			return null;
		}
	}

	/// <summary>The folder of everything that a kind of actor has.</summary>
	static string ActorFolder( string path )
	{
		// Those of the DLCs are in folders of their own.
		int depth = path.StartsWith( "meshes/actors/dlc" ) ? 4 : 3;
		return string.Join( '/', path.Split( '/' ).Take( depth ) );
	}

	/// <summary>The path of the prefab of a weapon that can be picked up, or null if it can't be.</summary>
	internal string FindWeapon( WeaponForm weapon ) => weapons.Find( weapon ) is { } mounted ? SkyrimWeapons.PrefabPath( mounted ) : null;

	/// <summary>The path of the prefab of arrows or bolts that can be picked up, or null if they can't be.</summary>
	internal string FindAmmo( AmmoForm form ) => weapons.Find( form ) is { } mounted ? SkyrimWeapons.AmmoPrefabPath( mounted ) : null;

	void AddSound( Dictionary<string, (ResourceType Type, ResourceLoader Loader)> found, SoundForm sound )
	{
		var files = sound.Files.Where( HasFile ).ToArray();
		foreach ( var file in files )
			found.TryAdd( file, (ResourceType.Sound, new SoundLoader( EntryOf( file ) )) );
		if ( files.Length > 0 )
			found.TryAdd( SkyrimWeapons.SoundPath( sound ), (ResourceType.GameResource, new SkyrimSoundLoader( sound, files )) );
	}

	void AddDoorSounds( Dictionary<string, (ResourceType Type, ResourceLoader Loader)> found )
	{
		foreach ( var (formId, form) in plugins.Models )
		{
			if ( form.Kind != FormKind.Door || form.Model is null || FindDoor( form.Model ) is not { } door )
				continue;
			var (open, close) = plugins.FindSounds( formId, door );
			if ( open is not null ) AddSound( found, open );
			if ( close is not null ) AddSound( found, close );
		}
	}

	void AddWeapons( Dictionary<string, (ResourceType Type, ResourceLoader Loader)> found )
	{
		var swings = new SkyrimSwings( ReadFile, FilePaths.Where( SkyrimArms.IsBehavior ).ToArray() );
		void Add( ResourceType type, string path, ResourceLoader loader ) => found.TryAdd( path, (type, loader) );

		foreach ( var weapon in weapons.All )
		{
			Add( ResourceType.Model, SkyrimWeapons.ModelPath( weapon.Model, true ), new SkyrimWeaponModelLoader( EntryOf( weapon.Model ), true ) { Flags = ResourceFlags.NeverRagdoll } );
			Add( ResourceType.Model, SkyrimWeapons.ModelPath( weapon.Model, false ), new SkyrimWeaponModelLoader( EntryOf( weapon.Model ), false ) { Flags = ResourceFlags.DeveloperOnly } );
			var view = SkyrimWeaponPrefab.FirstPersonModel( plugins, weapon, HasFile );
			if ( view is not null )
				Add( ResourceType.Model, SkyrimWeapons.ModelPath( view, true ), new SkyrimWeaponModelLoader( EntryOf( view ), true ) { Flags = ResourceFlags.DeveloperOnly } );
			Add( ResourceType.Model, SkyrimWeapons.ArmsPath( weapon, view ?? weapon.Model ), new SkyrimArmsLoader( plugins, weapon, view ?? weapon.Model ) { Flags = ResourceFlags.DeveloperOnly } );
			if ( SkyrimRig.Find( weapon ) is { } rig )
			{
				foreach ( var path in new[] { weapon.Model, view }.Where( x => x is not null ) )
					Add( ResourceType.Model, SkyrimWeapons.RigPath( path ), new SkyrimRigLoader( EntryOf( path ), rig ) { Flags = ResourceFlags.DeveloperOnly } );
			}
			if ( plugins.FindSpell( weapon ) is { } spell )
				AddProjectile( found, spell.Projectile );

			foreach ( var sound in weapons.SoundsOf( weapon ) )
				AddSound( found, sound );
			if ( SkyrimArms.Ranged( weapon, plugins.FindSpell( weapon )?.IsContinuous == true ) is { } clips )
			{
				foreach ( var (_, name, _) in new[] { clips.Draw, clips.Release }.SelectMany( swings.ReadSounds ) )
				{
					if ( plugins.FindSound( name ) is { } sound ) AddSound( found, sound );
				}
			}

			var prefab = new SkyrimWeaponPrefab( plugins, weapons, weapon, swings );
			if ( weapon.IsPlayable )
				prefab.Tags.Add( "weapon" );
			Add( ResourceType.PrefabFile, SkyrimWeapons.PrefabPath( weapon ), prefab );
		}

		foreach ( var ammo in weapons.Ammo )
		{
			var projectile = plugins.Projectiles[ammo.Projectile];
			AddProjectile( found, projectile );
			foreach ( var sound in weapons.SoundsOf( projectile, 0 ) )
				AddSound( found, sound );

			var model = SkyrimWeapons.ModelPath( ammo.Model, true );
			Add( ResourceType.Model, model, new SkyrimWeaponModelLoader( EntryOf( ammo.Model ), true ) { Flags = ResourceFlags.NeverRagdoll } );
			Add( ResourceType.GameResource, SkyrimWeapons.AmmoPath( ammo ), new SkyrimAmmoLoader( plugins, weapons, ammo ) );
			Add( ResourceType.PrefabFile, SkyrimWeapons.AmmoPrefabPath( ammo ), new AmmoPrefab( ammo.Name, SkyrimWeapons.AmmoPath( ammo ), model ) );
		}
	}

	void AddProjectile( Dictionary<string, (ResourceType Type, ResourceLoader Loader)> found, ProjectileForm projectile )
	{
		if ( projectile.Model is null || !HasFile( projectile.Model ) )
			return;
		foreach ( bool isFlying in new[] { true, false } )
			found.TryAdd( SkyrimWeapons.ProjectilePath( projectile.Model, isFlying ), (ResourceType.Model, new SkyrimProjectileLoader( EntryOf( projectile.Model ), isFlying ) { Flags = ResourceFlags.DeveloperOnly }) );
	}

	protected override void Shutdown()
	{
		base.Shutdown();
		plugins = null;
		weapons = null;
		projected.Clear();
	}
}
