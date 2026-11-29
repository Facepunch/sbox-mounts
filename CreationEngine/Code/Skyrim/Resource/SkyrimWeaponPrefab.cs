using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// The arms that players see themselves have.
/// </summary>
public static class SkyrimArms
{
	const string Root = "meshes/actors/character/_1stperson";

	public const string Skeleton = $"{Root}/skeleton.nif";
	public const string Bones = $"{Root}/characterassets/skeletonfirst.hkx";
	public const string CameraBone = "Camera1st [Cam1]";

	/// <summary>The body parts they're made of.</summary>
	public static readonly string[] Meshes =
	[
		"meshes/actors/character/character assets/1stpersonmalebody_1.nif",
		"meshes/actors/character/character assets/1stpersonmalehands_1.nif",
	];

	public static bool IsBehavior( string path ) => path.StartsWith( $"{Root}/behaviors/" ) && path.EndsWith( ".hkx" );

	static string Clip( string name ) => $"{Root}/animations/{name}.hkx";

	static string Style( SkyrimWeaponType type ) => type switch
	{
		SkyrimWeaponType.Greatsword => "2hm",
		SkyrimWeaponType.BattleAxe => "2hw",
		_ => "1hm",
	};

	public static string Idle( SkyrimWeaponType type ) => Clip( $"{Style( type )}_idle" );

	public static string Draw( SkyrimWeaponType type ) => Clip( type switch
	{
		SkyrimWeaponType.Dagger => "dag_equip",
		SkyrimWeaponType.WarAxe => "axe_equip",
		SkyrimWeaponType.Mace => "mac_equip",
		SkyrimWeaponType.Greatsword => "2hc_equip",
		SkyrimWeaponType.BattleAxe => "2hw_equip",
		_ => "1hm_equip",
	} );

	public static string[] Attacks( SkyrimWeaponType type ) => [Clip( $"{Style( type )}_attackright" ), Clip( $"{Style( type )}_attackleft" )];
	public static string PowerAttack( SkyrimWeaponType type ) => Clip( $"{Style( type )}_attackpower" );

	public static IEnumerable<string> All( SkyrimWeaponType type ) => [Idle( type ), Draw( type ), .. Attacks( type ), PowerAttack( type )];
}

/// <summary>
/// Puts together the arms that hold weapons of a type.
/// </summary>
public sealed class SkyrimArmsLoader( SkyrimPlugins plugins, SkyrimWeaponType type ) : ActorLoader
{
	/// <summary>What players start out as.</summary>
	const uint Player = 7;

	protected override NifSkeleton ReadSkeleton() => new( Host.OpenNif( SkyrimArms.Skeleton ) );

	protected override void AddMeshes( ModelBuilder builder, NifSkeleton skeleton )
	{
		var materials = new Dictionary<SurfaceMaterial, Material>();
		foreach ( var path in SkyrimArms.Meshes.Where( Host.HasFile ) )
		{
			var file = Host.OpenNif( path );
			foreach ( var shape in new NifScene( file, skeleton ).Shapes )
			{
				if ( file.Format.ReadMaterial( file, shape ) is not SkyrimMaterial { IsInvisible: false } surface )
					continue;
				if ( surface.Tint == SkyrimTint.Skin && plugins.Actors.TryGetValue( Player, out var player ) && player.HasSkinTint )
					surface = surface with { TintColor = player.SkinTint };
				AddShape( builder, shape, shape.Indices, surface, materials );
			}
		}
	}

	protected override IEnumerable<ActorAnimation> ReadAnimations()
	{
		var names = new HkxFile( Host.ReadFile( SkyrimArms.Bones ) ).ReadBones();
		foreach ( var path in SkyrimArms.All( type ).Where( Host.HasFile ) )
		{
			var animation = SkyrimActorLoader.ReadAnimation( Host, path, names, path == SkyrimArms.Idle( type ) );
			if ( animation is not null )
				yield return animation;
		}
	}
}

/// <summary>
/// Describes a weapon for its prefab.
/// </summary>
public sealed class SkyrimWeaponPrefab( SkyrimPlugins plugins, SkyrimWeapons weapons, WeaponForm weapon, SkyrimSwings swings ) : WeaponPrefab
{
	/// <summary>How far weapons reach, before their own reach. It's a setting that nothing changes.</summary>
	const float CombatDistance = 141;

	/// <summary>How much of two-handed attacks players don't wait for. Axes are assumed to be like swords, whose behavior says.</summary>
	const float TwoHandedStart = 1 / 3f;

	const string HandBone = "WEAPON";

	protected override WeaponDescription Describe()
	{
		var type = weapon.Type;
		bool isTwoHanded = type is SkyrimWeaponType.Greatsword or SkyrimWeaponType.BattleAxe;
		var skeleton = new NifSkeleton( Host.OpenNif( SkyrimArms.Skeleton ) );
		int camera = skeleton.IndexOf( SkyrimArms.CameraBone );
		return new WeaponDescription
		{
			Name = weapon.Name,
			Value = weapon.Value,
			Damage = weapon.Damage,
			Reach = CombatDistance * weapon.Reach,
			Speed = weapon.Speed,
			CanDrop = weapon.CanDrop,
			IsTwoHanded = isTwoHanded,
			HoldType = isTwoHanded ? WeaponHolds.MeleeTwoHanded : WeaponHolds.Melee,
			DrawnModel = SkyrimWeapons.ModelPath( weapon.Model, true ),
			SheathedModel = SkyrimWeapons.ModelPath( weapon.Model, false ),
			HandBone = HandBone,
			SheathBone = type switch
			{
				SkyrimWeaponType.Sword => "WeaponSword",
				SkyrimWeaponType.Dagger => "WeaponDagger",
				SkyrimWeaponType.WarAxe => "WeaponAxe",
				SkyrimWeaponType.Mace => "WeaponMace",
				_ => "WeaponBack",
			},
			ArmsModel = SkyrimWeapons.ArmsPath( type ),
			ViewModel = FirstPersonModel( plugins, weapon, Host.HasFile ) is { } view ? SkyrimWeapons.ModelPath( view, true ) : null,
			ViewOrigin = camera < 0 ? default : skeleton.Bones[camera].World.Translation,
			IdleClip = SkyrimClips.NameOf( SkyrimArms.Idle( type ) ),
			DrawClip = SkyrimClips.NameOf( SkyrimArms.Draw( type ) ),
			Attacks = SkyrimArms.Attacks( type ).Select( x => swings.Read( x, isTwoHanded ? TwoHandedStart : 0 ) ).ToArray(),
			PowerAttack = swings.Read( SkyrimArms.PowerAttack( type ) ),
			SwingSound = Sound( weapon.SwingSound ),
			DrawSound = Sound( weapon.DrawSound ),
			SheatheSound = Sound( weapon.SheatheSound ),
			ImpactSounds = weapons.ImpactSounds( weapon ).Select( x => (x.Surface, Sound( x.Sound )) ).Where( x => x.Item2 is not null ).ToArray(),
		};
	}

	/// <summary>The path of what's seen of a weapon in first person, or null if it's no different.</summary>
	public static string FirstPersonModel( SkyrimPlugins plugins, WeaponForm weapon, Func<string, bool> exists ) =>
		plugins.Statics.TryGetValue( weapon.FirstPersonModel, out var form ) && form.Model is { } path && path != weapon.Model && exists( path ) ? path : null;

	string Sound( uint form ) => plugins.Sounds.TryGetValue( form, out var sound ) ? Sound( sound ) : null;
	string Sound( SoundForm sound ) => sound.Files.Any( Host.HasFile ) ? SkyrimWeapons.SoundPath( sound ) : null;
}
