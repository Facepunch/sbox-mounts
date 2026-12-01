using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// The weapons that are mounted. Most of the game's are others with an enchantment, which aren't.
/// </summary>
public sealed class SkyrimWeapons
{
	const int MaxTemplates = 8;

	/// <summary>Those that are conjured are only seen by their effects.</summary>
	const string BoundWeapons = "meshes/weapons/boundweapons/";

	readonly SkyrimPlugins plugins;
	readonly Dictionary<(string Name, string Model), WeaponForm> forms = [];
	readonly Dictionary<string, AmmoForm> ammo = [];

	/// <summary>Those that are mounted.</summary>
	public IEnumerable<WeaponForm> All => forms.Values;

	/// <summary>Arrows and bolts that are mounted.</summary>
	public IEnumerable<AmmoForm> Ammo => ammo.Values;

	/// <summary>What there's no one to hold, or that would only be seen by what holds it.</summary>
	static readonly string[] excludedRanged = ["Dummy", "Trap", "Catapult", "Ballista", "Sphere", "SpearThrower", "Illusion"];

	/// <param name="plugins">What has the weapons.</param>
	/// <param name="exists">Whether there's a file.</param>
	/// <param name="isExcluded">Whether one with an editor ID shouldn't be mounted.</param>
	public SkyrimWeapons( SkyrimPlugins plugins, Func<string, bool> exists, Func<string, bool> isExcluded )
	{
		this.plugins = plugins;
		// Some are given out at several strengths.
		foreach ( var weapon in plugins.Weapons.Values.OrderBy( x => !x.IsPlayable ).ThenBy( x => x.FormId ) )
		{
			if ( IsMounted( weapon ) && weapon.Name.Length > 0 && weapon.Model is not null && exists( weapon.Model ) && !weapon.Model.StartsWith( BoundWeapons ) && !isExcluded( weapon.EditorId ) )
				forms.TryAdd( (weapon.Name, weapon.Model), weapon );
		}

		foreach ( var form in plugins.Ammo.Values.Where( x => x.IsPlayable ).OrderBy( x => x.FormId ) )
		{
			if ( form.Damage > 0 && form.Name.Length > 0 && form.Model is not null && exists( form.Model ) && !form.Model.StartsWith( BoundWeapons ) && !isExcluded( form.EditorId ) && !IsExcludedRanged( form.EditorId )
				&& plugins.Projectiles.TryGetValue( form.Projectile, out var projectile ) && projectile.Type == SkyrimProjectileType.Arrow && projectile.Model is not null && exists( projectile.Model ) )
				ammo.TryAdd( form.Name, form );
		}
	}

	bool IsMounted( WeaponForm weapon )
	{
		// Staffs are all of them enchanted, and are no different apart from that.
		if ( weapon.Type == SkyrimWeaponType.Staff )
			return plugins.FindSpell( weapon ) is not null;
		return weapon.Template == 0 && (weapon.IsMelee || weapon.IsRanged && weapon.Damage > 0 && !IsExcludedRanged( weapon.EditorId ));
	}

	static bool IsExcludedRanged( string editorId ) => excludedRanged.Any( x => editorId.Contains( x, StringComparison.OrdinalIgnoreCase ) );

	/// <summary>What a weapon can shoot, from what's most like it on. Empty if it needs nothing.</summary>
	public IEnumerable<AmmoForm> AmmoFor( WeaponForm weapon )
	{
		if ( weapon.Type is not (SkyrimWeaponType.Bow or SkyrimWeaponType.Crossbow) )
			return [];

		var fitting = ammo.Values.Where( x => x.IsBolt == (weapon.Type == SkyrimWeaponType.Crossbow) ).OrderBy( x => x.FormId ).ToArray();
		var own = fitting.FirstOrDefault( x => FolderOf( x.Model ) == FolderOf( weapon.Model ) && plugins.Projectiles[x.Projectile].Explosion == 0 );
		return own is null ? fitting : fitting.Where( x => x != own ).Prepend( own );
	}

	/// <summary>The one that's mounted in place of some arrows or bolts, or null if there's none.</summary>
	public AmmoForm Find( AmmoForm form ) => form is null ? null : ammo.GetValueOrDefault( form.Name );

	static string FolderOf( string path ) => path[..path.LastIndexOf( '/' )];

	/// <summary>The one that's mounted in place of a weapon, or null if there's none.</summary>
	public WeaponForm Find( WeaponForm weapon )
	{
		for ( int depth = 0; weapon is not null && depth < MaxTemplates; depth++ )
		{
			if ( forms.TryGetValue( (weapon.Name, weapon.Model), out var form ) )
				return form;
			weapon = plugins.Weapons.GetValueOrDefault( weapon.Template );
		}
		return null;
	}

	/// <summary>The path of a weapon's prefab.</summary>
	public static string PrefabPath( WeaponForm weapon ) => $"entities/weapons/{weapon.EditorId.ToLowerInvariant()}.prefab";

	/// <summary>The path of a weapon's model.</summary>
	/// <param name="path">The path of its NIF.</param>
	/// <param name="drawn">Whether it's out of its scabbard.</param>
	public static string ModelPath( string path, bool drawn ) => $"weapons/{(drawn ? "drawn" : "sheathed")}/{path}";

	/// <summary>The path of the sound event for what something sounds like.</summary>
	public static string SoundPath( SoundForm sound ) => $"sounds/{sound.EditorId.ToLowerInvariant()}.sound";

	/// <summary>The path of the model of the arms that hold weapons like one in first person.</summary>
	/// <param name="weapon">The weapon.</param>
	/// <param name="shown">The path of what's seen of it, which staffs are held to suit.</param>
	public static string ArmsPath( WeaponForm weapon, string shown ) =>
		$"weapons/arms/{weapon.Type.ToString().ToLowerInvariant()}{(weapon.Type == SkyrimWeaponType.Staff ? $"/{shown}" : SkyrimArms.IsDwarven( weapon ) ? "_dwarven" : "")}";

	/// <summary>The path of the model of a weapon that moves as it's drawn.</summary>
	/// <param name="path">The path of its NIF.</param>
	public static string RigPath( string path ) => $"weapons/rigs/{path}";

	/// <summary>The path of the model of something that's shot.</summary>
	/// <param name="path">The path of its NIF.</param>
	/// <param name="isFlying">Whether it's seen along with what trails behind it.</param>
	public static string ProjectilePath( string path, bool isFlying ) => $"weapons/{(isFlying ? "flying" : "held")}/{path}";

	/// <summary>The path of what arrows or bolts are.</summary>
	public static string AmmoPath( AmmoForm form ) => $"ammo/{form.EditorId.ToLowerInvariant()}.ammo";

	/// <summary>The path of the prefab of arrows or bolts.</summary>
	public static string AmmoPrefabPath( AmmoForm form ) => $"entities/ammo/{form.EditorId.ToLowerInvariant()}.prefab";

	/// <summary>The game's material for each surface.</summary>
	public static readonly IReadOnlyDictionary<string, string> Materials = new Dictionary<string, string>
	{
		["default"] = "MaterialStone",
		["flesh"] = "MaterialSkin",
		["wood"] = "MaterialWoodLight",
		["metal"] = "MaterialHeavyMetal",
		["dirt"] = "MaterialDirt",
		["grass"] = "MaterialGrass",
		["glass"] = "MaterialGlass",
		["fabric"] = "MaterialCloth",
		["ceramic"] = "MaterialBottle",
		["water"] = "MaterialWater",
		["ice"] = "MaterialIce",
		["snow"] = "MaterialSnow",
		["sand"] = "MaterialSand",
	};

	/// <summary>The sound of a weapon that hits each surface, where there's one.</summary>
	public IEnumerable<(string Surface, SoundForm Sound)> ImpactSounds( WeaponForm weapon )
	{
		foreach ( var (surface, material) in Materials )
		{
			if ( plugins.Sounds.TryGetValue( plugins.ImpactSound( plugins.FindSpell( weapon )?.Effect.Impacts ?? weapon.Impacts, material ), out var sound ) )
				yield return (surface, sound);
		}
	}

	/// <summary>Everything that a weapon sounds like, apart from what its animations have it.</summary>
	public IEnumerable<SoundForm> SoundsOf( WeaponForm weapon )
	{
		var spell = plugins.FindSpell( weapon );
		return new[] { weapon.AttackSound, weapon.SwingSound, weapon.DrawSound, weapon.SheatheSound, spell?.Effect.ChargeSound ?? 0, spell?.Effect.ReleaseSound ?? 0 }
			.Where( plugins.Sounds.ContainsKey ).Select( x => plugins.Sounds[x] )
			.Concat( ImpactSounds( weapon ).Select( x => x.Sound ) )
			.Concat( spell is null ? [] : SoundsOf( spell.Projectile, spell.Effect.Explosion ) );
	}

	/// <summary>Everything that something that's shot sounds like.</summary>
	public IEnumerable<SoundForm> SoundsOf( ProjectileForm projectile, uint explosion ) =>
		new[] { projectile.Sound, FindExplosion( projectile, explosion )?.Sound ?? 0 }.Where( plugins.Sounds.ContainsKey ).Select( x => plugins.Sounds[x] );

	/// <summary>What happens where something that's shot hits, or null.</summary>
	ExplosionForm FindExplosion( ProjectileForm projectile, uint explosion ) => plugins.Explosions.GetValueOrDefault( projectile.Explosion ) ?? plugins.Explosions.GetValueOrDefault( explosion );

	/// <summary>
	/// Describe something that's shot.
	/// </summary>
	/// <param name="host">The mount.</param>
	/// <param name="projectile">What it is.</param>
	/// <param name="effect">The form of what else happens where it hits, or zero.</param>
	/// <param name="effectDamage">How much that hurts.</param>
	public ProjectileDescription Describe( CreationMount host, ProjectileForm projectile, uint effect = 0, float effectDamage = 0 )
	{
		var explosion = FindExplosion( projectile, effect );
		var light = plugins.Lights.GetValueOrDefault( projectile.Light );
		bool isSeen = projectile.Model is not null && host.HasFile( projectile.Model ) && projectile.Type != SkyrimProjectileType.Beam;
		string Sound( uint form ) => plugins.Sounds.TryGetValue( form, out var sound ) && sound.Files.Any( host.HasFile ) ? SoundPath( sound ) : null;
		return new ProjectileDescription
		{
			Model = isSeen ? ProjectilePath( projectile.Model, true ) : null,
			StuckModel = isSeen && projectile.Type == SkyrimProjectileType.Arrow ? ProjectilePath( projectile.Model, false ) : null,
			Speed = projectile.Speed,
			Gravity = projectile.Gravity,
			Range = projectile.Range,
			IsBeam = projectile.Type == SkyrimProjectileType.Beam,
			Color = light is null ? Color.White : SkyrimLight.ToLinear( light.Color, light.Fade ),
			LightRadius = light?.Radius ?? 0,
			ExplosionRadius = explosion?.Radius ?? 0,
			ExplosionDamage = explosion is null ? 0 : plugins.DamageOf( explosion ) + (projectile.Explosion == 0 ? effectDamage : 0),
			FlySound = Sound( projectile.Sound ),
			ExplosionSound = Sound( explosion?.Sound ?? 0 ),
		};
	}
}

/// <summary>
/// Builds a weapon's model, without the blood that comes with it.
/// </summary>
public sealed class SkyrimWeaponModelLoader( ArchiveEntry entry, bool drawn ) : ModelLoader( entry )
{
	protected override bool Includes( NifShape shape, SurfaceMaterial surface ) => base.Includes( shape, surface ) && IsSeen( shape, surface, drawn );

	internal static bool IsSeen( NifShape shape, SurfaceMaterial surface, bool drawn )
	{
		if ( drawn && shape.Name.StartsWith( "Scb", StringComparison.OrdinalIgnoreCase ) )
			return false;
		return (surface as SkyrimMaterial)?.Color?.Replace( '\\', '/' ).Contains( "textures/blood/", StringComparison.OrdinalIgnoreCase ) != true;
	}
}

/// <summary>
/// Builds the model of something that's shot.
/// </summary>
public sealed class SkyrimProjectileLoader( ArchiveEntry entry, bool isFlying ) : ModelLoader( entry )
{
	protected override bool Includes( NifShape shape, SurfaceMaterial surface ) => base.Includes( shape, surface ) && (isFlying || surface is not SkyrimMaterial { IsEffect: true });
}

/// <summary>
/// Builds the model of a bow or crossbow that moves as it's drawn.
/// </summary>
public sealed class SkyrimRigLoader( ArchiveEntry entry, SkyrimRig rig ) : ActorLoader
{
	protected override NifSkeleton ReadSkeleton() => new( Host.OpenNif( entry ) );

	protected override void AddMeshes( ModelBuilder builder, NifSkeleton skeleton )
	{
		var file = Host.OpenNif( entry );
		foreach ( var shape in new NifScene( file, skeleton ).Shapes )
		{
			if ( file.Format.ReadMaterial( file, shape ) is SkyrimMaterial { IsInvisible: false } surface && SkyrimWeaponModelLoader.IsSeen( shape, surface, true ) )
				AddShape( builder, shape, shape.Indices, surface );
		}
	}

	protected override IEnumerable<ActorAnimation> ReadAnimations()
	{
		if ( !Host.HasFile( rig.Bones ) )
			yield break;

		var names = new HkxFile( Host.ReadFile( rig.Bones ) ).ReadBones();
		foreach ( var path in rig.Clips.Where( Host.HasFile ) )
		{
			if ( SkyrimActorLoader.ReadAnimation( Host, path, names, path == rig.Hold ) is not { } animation )
				continue;

			yield return animation;
			// Bows are back to how they were once they've been let go, and crossbows are ready until then.
			if ( path == rig.Release )
				yield return animation with { Name = SkyrimRig.Rest, Looping = true, Frames = [rig.IsLoaded ? animation.Frames.First() : animation.Frames.Last()] };
		}
	}
}

/// <summary>
/// How a bow or crossbow moves.
/// </summary>
/// <param name="Folder">The folder of all that they share.</param>
/// <param name="Assets">The name of the folder of their bones.</param>
/// <param name="Animations">The name of the folder of their animations.</param>
/// <param name="IsLoaded">Whether it's ready while nothing is done with it.</param>
public sealed record SkyrimRig( string Folder, string Assets, string Animations, bool IsLoaded )
{
	/// <summary>The name of the animation of one that nothing is done with.</summary>
	public const string Rest = "rest";

	static readonly SkyrimRig bow = new( "meshes/weapons/bow", "character assets", "animations", false );
	static readonly SkyrimRig crossbow = new( "meshes/dlc01/weapons/crossbow", "character assets", "animations", true );
	static readonly SkyrimRig dwarvenCrossbow = new( "meshes/dlc01/weapons/crossbow", "character assets dwarven", "animationsdwarven", true );

	/// <summary>How a weapon moves, or null if it doesn't.</summary>
	public static SkyrimRig Find( WeaponForm weapon ) => weapon.Type switch
	{
		SkyrimWeaponType.Bow => bow,
		SkyrimWeaponType.Crossbow => SkyrimArms.IsDwarven( weapon ) ? dwarvenCrossbow : crossbow,
		_ => null
	};

	string Clip( string name ) => $"{Folder}/{Animations}/{name}.hkx";

	public string Bones => $"{Folder}/{Assets}/skeleton.hkx";
	public string Draw => IsLoaded ? null : Clip( "bow_drawlight" );
	public string Hold => IsLoaded ? null : Clip( "bow_idledrawn" );
	public string Release => Clip( IsLoaded ? "crossbow_release" : "bow_release" );

	public IEnumerable<string> Clips => new[] { Draw, Hold, Release }.Where( x => x is not null );
}

/// <summary>
/// A sound file.
/// </summary>
public sealed class SoundLoader( ArchiveEntry entry ) : ResourceLoader<CreationMount>
{
	protected override object Load() => SoundFile.FromWav( Path, entry.Read(), new SoundFile.LoadOptions { Loop = false } );
}

/// <summary>
/// What something sounds like.
/// </summary>
/// <param name="sound">What it sounds like.</param>
/// <param name="files">The paths of those of its files that there are.</param>
public sealed class SkyrimSoundLoader( SoundForm sound, string[] files ) : ResourceLoader<CreationMount>
{
	protected override object Load() => new SoundEvent
	{
		Sounds = files.Select( x => SoundFile.Load( $"mount://{Host.Ident}/{x}.vsnd" ) ).ToList(),
		SelectionMode = SoundEvent.SoundSelectionMode.Random,
		Volume = new RangedFloat( sound.Volume - sound.VolumeVariance, sound.Volume ),
		Pitch = new RangedFloat( sound.Pitch - sound.PitchVariance, sound.Pitch + sound.PitchVariance ),
	};
}
