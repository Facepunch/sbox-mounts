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

	/// <summary>Whether it's one of the crossbows that are held like no others are.</summary>
	public static bool IsDwarven( WeaponForm weapon ) => weapon.Type == SkyrimWeaponType.Crossbow && weapon.Model?.Contains( "dwarven" ) == true;

	static string Clip( string name ) => $"{Root}/animations/{name}.hkx";

	static string Style( SkyrimWeaponType type ) => type switch
	{
		SkyrimWeaponType.Greatsword => "2hm",
		SkyrimWeaponType.BattleAxe => "2hw",
		_ => "1hm",
	};

	public static string Idle( WeaponForm weapon ) => Clip( weapon.Type switch
	{
		SkyrimWeaponType.Bow => "bow_idleheld",
		SkyrimWeaponType.Crossbow => "dlc01/crossbow_idleheld",
		SkyrimWeaponType.Staff => "staffright_idle",
		_ => $"{Style( weapon.Type )}_idle"
	} );

	public static string Draw( WeaponForm weapon ) => Clip( weapon.Type switch
	{
		SkyrimWeaponType.Dagger => "dag_equip",
		SkyrimWeaponType.WarAxe => "axe_equip",
		SkyrimWeaponType.Mace => "mac_equip",
		SkyrimWeaponType.Greatsword => "2hc_equip",
		SkyrimWeaponType.BattleAxe => "2hw_equip",
		SkyrimWeaponType.Bow => "bow_equip",
		SkyrimWeaponType.Crossbow => "dlc01/crossbow_equip",
		SkyrimWeaponType.Staff => "staffright_equip",
		_ => "1hm_equip",
	} );

	public static string[] Attacks( WeaponForm weapon ) => weapon.IsRanged ? [] : [Clip( $"{Style( weapon.Type )}_attackright" ), Clip( $"{Style( weapon.Type )}_attackleft" )];
	public static string PowerAttack( WeaponForm weapon ) => weapon.IsRanged ? null : Clip( $"{Style( weapon.Type )}_attackpower" );

	/// <summary>How a weapon is shot, or null if it isn't.</summary>
	/// <param name="weapon">The weapon.</param>
	/// <param name="isContinuous">Whether it goes on for as long as it's held.</param>
	public static SkyrimRangedClips Ranged( WeaponForm weapon, bool isContinuous )
	{
		var suffix = IsDwarven( weapon ) ? "dwarven" : "";
		return weapon.Type switch
		{
			SkyrimWeaponType.Bow => new( Clip( "bow_drawlight" ), Clip( "bow_idledrawn" ), Clip( "bow_release" ) ),
			SkyrimWeaponType.Crossbow => new( Clip( $"dlc01/crossbow_aim{suffix}" ), Clip( $"dlc01/crossbow_idledrawn{suffix}" ), Clip( $"dlc01/crossbow_release{suffix}" ) ),
			SkyrimWeaponType.Staff when isContinuous => new( Clip( "stfmagicright_preaimcon" ), Clip( "stfmagicright_aimconloop" ), Clip( "stfmagicright_release" ) ),
			SkyrimWeaponType.Staff => new( Clip( "stfmagicright_precharge" ), Clip( "stfmagicright_readyloop" ), Clip( "stfmagicright_release" ) ),
			_ => null
		};
	}

	/// <summary>An animation in which the right hand is closed.</summary>
	public static readonly string Fist = Clip( "1hm_idle" );

	/// <summary>How much of a hold there is of an arrow some time into drawing a bow.</summary>
	/// <param name="time">The time.</param>
	/// <param name="start">When there starts to be an arrow.</param>
	public static float ArrowHold( float time, float start )
	{
		const float End = 1, EaseIn = 0.1f, EaseOut = 0.3f;
		return Math.Clamp( Math.Min( (time - start) / EaseIn + 1, (End - time) / EaseOut ), 0, 1 );
	}

	/// <summary>Those that start over once they end.</summary>
	public static IEnumerable<string> Looping( WeaponForm weapon ) => new[] { Idle( weapon ), Ranged( weapon, false )?.Hold, Ranged( weapon, true )?.Hold }.Where( x => x is not null ).Distinct();

	public static IEnumerable<string> All( WeaponForm weapon ) =>
		new[] { Draw( weapon ), PowerAttack( weapon ), Ranged( weapon, false )?.Draw, Ranged( weapon, true )?.Draw, Ranged( weapon, false )?.Release }
			.Concat( Attacks( weapon ) ).Where( x => x is not null ).Concat( Looping( weapon ) ).Distinct();
}

/// <summary>
/// Puts together the arms that hold weapons like one.
/// </summary>
/// <param name="plugins">What has the weapon.</param>
/// <param name="weapon">The weapon.</param>
/// <param name="shown">The path of what's seen of it.</param>
public sealed class SkyrimArmsLoader( SkyrimPlugins plugins, WeaponForm weapon, string shown ) : ActorLoader
{
	/// <summary>What players start out as.</summary>
	const uint Player = 7;

	protected override NifSkeleton ReadSkeleton() => new( Host.OpenNif( SkyrimArms.Skeleton ) );

	protected override void AddMeshes( ModelBuilder builder, NifSkeleton skeleton )
	{
		foreach ( var path in SkyrimArms.Meshes.Where( Host.HasFile ) )
		{
			var file = Host.OpenNif( path );
			foreach ( var shape in new NifScene( file, skeleton ).Shapes )
			{
				if ( file.Format.ReadMaterial( file, shape ) is not SkyrimMaterial { IsInvisible: false } surface )
					continue;
				if ( surface.Tint == SkyrimTint.Skin && plugins.Actors.TryGetValue( Player, out var player ) && player.HasSkinTint )
					surface = surface with { TintColor = player.SkinTint };
				AddShape( builder, shape, shape.Indices, surface );
			}
		}
	}

	protected override IEnumerable<ActorAnimation> ReadAnimations()
	{
		var names = new HkxFile( Host.ReadFile( SkyrimArms.Bones ) ).ReadBones();
		var looping = SkyrimArms.Looping( weapon ).ToHashSet();
		var grip = weapon.Type is SkyrimWeaponType.Staff or SkyrimWeaponType.Bow ? ReadGrip( names ) : null;
		var shaft = weapon.Type == SkyrimWeaponType.Staff && grip is not null ? ReadShaft( names, grip ) : null;
		foreach ( var path in SkyrimArms.All( weapon ).Where( Host.HasFile ) )
		{
			if ( SkyrimActorLoader.ReadAnimation( Host, path, names, looping.Contains( path ) ) is not { } animation )
				continue;

			if ( shaft is not null )
				animation = animation with { Frames = animation.Frames.Select( x => grip.HoldShaft( animation.Bones, x, shaft ) ) };
			else if ( weapon.Type == SkyrimWeaponType.Bow && grip is not null && path == SkyrimArms.Ranged( weapon, false ).Draw )
				animation = HoldArrow( animation, grip, Host.ReadFile( path ) );
			yield return animation;
		}
	}

	/// <summary>How a staff is held, which is the same whatever is done with it.</summary>
	SkyrimGrip.Shaft ReadShaft( string[] names, SkyrimGrip grip )
	{
		var file = Host.OpenNif( shown );
		var shapes = new NifScene( file ).Shapes.Where( x => file.Format.ReadMaterial( file, x ) is SkyrimMaterial { IsInvisible: false, IsEffect: false } surface && SkyrimWeaponModelLoader.IsSeen( x, surface, true ) );
		return SkyrimActorLoader.ReadAnimation( Host, SkyrimArms.Idle( weapon ), names, true ) is { } idle
			? grip.FindShaft( idle.Bones, idle.Frames.First(), new SkyrimShaft( shapes ) ) : null;
	}

	SkyrimGrip ReadGrip( string[] names )
	{
		var skeleton = ReadSkeleton();
		return SkyrimActorLoader.ReadAnimation( Host, SkyrimArms.Fist, names, true ) is { } fist
			? new SkyrimGrip( skeleton, fist.Bones, fist.Frames.First(), SkyrimArms.Meshes.Where( Host.HasFile ).SelectMany( x => new NifScene( Host.OpenNif( x ), skeleton ).Shapes ) ) : null;
	}

	static ActorAnimation HoldArrow( ActorAnimation animation, SkyrimGrip grip, byte[] bytes )
	{
		// Arrows lie loosely in the hand until they're on the string, from where it's on that.
		float start = HkxEvents.ReadAnimation( bytes ).FirstOrDefault( x => x.Name == "arrowAttach" ).Time;
		return animation with { Frames = animation.Frames.Select( ( x, i ) => grip.HoldArrow( animation.Bones, x, SkyrimArms.ArrowHold( i / animation.FrameRate, start ) ) ) };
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

	/// <summary>How far off actors can be, in degrees. It's a setting that nothing changes.</summary>
	const float ActorSpread = 4;

	/// <summary>How far away actors shoot from at most, which is that of nearly every bow.</summary>
	const float MaxActorRange = 2000;

	const string RightHand = "WEAPON", LeftHand = "SHIELD";

	/// <summary>
	/// Where arrows are on bows that are drawn, as they're animated, and bolts on crossbows. Those are animated above or
	/// inside of them, so that's where they lie on them instead: in front of the string, and under the clip.
	/// </summary>
	static readonly Vector3 arrowPosition = new( 13.2f, 5, -2.9f ), boltPosition = new( 0, 25.4f, -1.45f );

	protected override WeaponDescription DescribeWeapon()
	{
		var type = weapon.Type;
		bool isTwoHanded = type is SkyrimWeaponType.Greatsword or SkyrimWeaponType.BattleAxe or SkyrimWeaponType.Crossbow;
		var spell = plugins.FindSpell( weapon );
		var ranged = weapon.IsRanged ? DescribeRanged( spell ) : null;
		return new WeaponDescription
		{
			Name = weapon.Name,
			Value = weapon.Value,
			Damage = spell?.Damage ?? weapon.Damage,
			Reach = ranged is null ? CombatDistance * weapon.Reach : ranged.Spell?.Range ?? plugins.Projectiles[weapons.AmmoFor( weapon ).First().Projectile].Range,
			Speed = weapon.Speed,
			CanDrop = weapon.CanDrop,
			IsTwoHanded = isTwoHanded,
			HoldType = type switch
			{
				// There's nothing closer for those, which are held upright in front. Only one of these has the hand closed.
				SkyrimWeaponType.Bow => WeaponHolds.Pistol,
				SkyrimWeaponType.Staff => WeaponHolds.Shoulder,
				SkyrimWeaponType.Crossbow => WeaponHolds.Rifle,
				_ => isTwoHanded ? WeaponHolds.MeleeTwoHanded : WeaponHolds.Melee
			},
			DrawnModel = SkyrimWeapons.ModelPath( weapon.Model, true ),
			SheathedModel = SkyrimWeapons.ModelPath( weapon.Model, false ),
			HandBone = type == SkyrimWeaponType.Bow ? LeftHand : RightHand,
			SheathBone = type switch
			{
				SkyrimWeaponType.Sword => "WeaponSword",
				SkyrimWeaponType.Dagger => "WeaponDagger",
				SkyrimWeaponType.WarAxe => "WeaponAxe",
				SkyrimWeaponType.Mace => "WeaponMace",
				SkyrimWeaponType.Bow or SkyrimWeaponType.Crossbow => "WeaponBow",
				SkyrimWeaponType.Staff => "WeaponStaff",
				_ => "WeaponBack",
			},
			GripRotation = type switch
			{
				// The limbs of bows are along the fist, and they point away from it.
				SkyrimWeaponType.Bow => Rotation.FromRoll( 180 ),
				// Crossbows are held like guns, and are the wrong way up.
				SkyrimWeaponType.Crossbow => Rotation.LookAt( Vector3.Left, Vector3.Backward ),
				_ => Rotation.Identity
			},
			ArmsModel = SkyrimWeapons.ArmsPath( weapon, View ?? weapon.Model ),
			ViewModel = View is { } view ? SkyrimWeapons.ModelPath( view, true ) : null,
			ViewBone = SkyrimArms.CameraBone,			IdleClip = SkyrimClips.NameOf( SkyrimArms.Idle( weapon ) ),
			DrawClip = SkyrimClips.NameOf( SkyrimArms.Draw( weapon ) ),
			Attacks = SkyrimArms.Attacks( weapon ).Select( x => swings.Read( x, isTwoHanded ? TwoHandedStart : 0 ) ).ToArray(),
			PowerAttack = SkyrimArms.PowerAttack( weapon ) is { } power ? swings.Read( power ) : null,
			Ranged = ranged,
			SwingSound = weapon.IsRanged ? null : Sound( weapon.SwingSound ),
			DrawSound = Sound( weapon.DrawSound ),
			SheatheSound = Sound( weapon.SheatheSound ),
			ImpactSounds = weapons.ImpactSounds( weapon ).Select( x => (x.Surface, Sound( x.Sound )) ).Where( x => x.Item2 is not null ).ToArray(),
		};
	}

	RangedDescription DescribeRanged( StaffSpell spell )
	{
		bool isBow = weapon.Type == SkyrimWeaponType.Bow;
		var clips = SkyrimArms.Ranged( weapon, spell?.IsContinuous == true );
		var attack = swings.ReadRanged( clips );
		if ( spell is { IsContinuous: false } )
			attack.DrawTime = attack.NockTime = Math.Max( spell.ChargeTime, attack.DrawTime );

		var rig = SkyrimRig.Find( weapon );
		var draw = Sounds( clips.Draw );
		var release = Sounds( clips.Release );
		if ( spell is not null )
		{
			// Those that go on are heard from when they start.
			if ( Sound( spell.Effect.ChargeSound ) is { } charge ) draw.Add( (0, charge, true) );
			if ( Sound( spell.Effect.ReleaseSound ) is { } cast ) (spell.IsContinuous ? draw : release).Add( (spell.IsContinuous ? 0 : attack.ReleaseTime, cast, false) );
		}
		else if ( Sound( weapon.AttackSound ) is { } shot )
		{
			release.Add( (attack.ReleaseTime, shot, false) );
		}

		return new RangedDescription
		{
			Attack = attack,
			Ammo = weapons.AmmoFor( weapon ).Select( SkyrimWeapons.AmmoPath ).ToArray(),
			Spell = spell is null ? null : weapons.Describe( Host, spell.Projectile, spell.Effect.Explosion, spell.Damage ),
			IsContinuous = spell?.IsContinuous == true,
			HasPower = isBow,
			BodyStyle = isBow ? SkyrimBody.Bow : null,
			// Staffs leave it to what they let go of.
			ActorRange = spell is null ? weapon.Range : Math.Min( spell.Projectile.Range, MaxActorRange ),
			ActorSpread = ActorSpread,
			RigModel = rig is null ? null : SkyrimWeapons.RigPath( weapon.Model ),
			ViewRigModel = rig is null || View is not { } view ? null : SkyrimWeapons.RigPath( view ),
			RigRest = rig is null ? null : SkyrimRig.Rest,
			RigDraw = SkyrimClips.NameOf( rig?.Draw ),
			RigHold = SkyrimClips.NameOf( rig?.Hold ),
			RigRelease = SkyrimClips.NameOf( rig?.Release ),
			// Actors only have arrows animated, but players have bolts as well while those are put in.
			ArrowBone = isBow ? RightHand : null,
			ViewArrowBone = isBow ? RightHand : LeftHand,
			ArrowPosition = isBow ? arrowPosition : boltPosition,
			ArrowRotation = isBow ? Rotation.FromYaw( -90 ) : Rotation.FromRoll( 180 ),
			TipPosition = spell is null ? default : new Vector3( 0, Top(), 0 ),
			DrawSounds = draw,
			ReleaseSounds = release,
		};
	}

	/// <summary>How far up its model goes.</summary>
	float Top() => new NifScene( Host.OpenNif( weapon.Model ) ).Shapes.SelectMany( x => x.Positions.Select( x.Transform.Apply ) ).Select( x => x.y ).DefaultIfEmpty().Max();

	/// <summary>The path of what's seen of it in first person, or null if it's no different.</summary>
	string View => FirstPersonModel( plugins, weapon, Host.HasFile );

	/// <summary>The path of what's seen of a weapon in first person, or null if it's no different.</summary>
	public static string FirstPersonModel( SkyrimPlugins plugins, WeaponForm weapon, Func<string, bool> exists ) =>
		plugins.Models.TryGetValue( weapon.FirstPersonModel, out var form ) && form.Model is { } path && path != weapon.Model && exists( path ) ? path : null;

	/// <summary>What an animation has be heard.</summary>
	List<(float Time, string Sound, bool IsCut)> Sounds( string clip ) =>
		swings.ReadSounds( clip ).Where( x => !IsForPerk( x.Sound ) ).Select( x => (x.Time, plugins.FindSound( x.Sound ) is { } sound ? Sound( sound ) : null, x.IsCut) ).Where( x => x.Item2 is not null ).ToList();

	/// <summary>Whether a sound is of doing something faster than those without some perk.</summary>
	public static bool IsForPerk( string sound ) => sound.EndsWith( "Perk" );

	string Sound( uint form ) => plugins.Sounds.TryGetValue( form, out var sound ) ? Sound( sound ) : null;
	string Sound( SoundForm sound ) => sound.Files.Any( Host.HasFile ) ? SkyrimWeapons.SoundPath( sound ) : null;
}

/// <summary>
/// Arrows or bolts.
/// </summary>
public sealed class SkyrimAmmoLoader( SkyrimPlugins plugins, SkyrimWeapons weapons, AmmoForm form ) : ResourceLoader<CreationMount>
{
	const int MaxReserve = 999;

	protected override object Load()
	{
		var projectile = plugins.Projectiles[form.Projectile];
		return new CreationAmmo
		{
			Title = form.Name,
			MaxReserve = MaxReserve,
			Damage = form.Damage,
			Projectile = Host.Build( weapons.Describe( Host, projectile ) ),
			HeldModel = Host.LoadMounted( SkyrimWeapons.ProjectilePath( projectile.Model, false ) ),
			QuiverModel = Host.LoadMounted( SkyrimWeapons.ModelPath( form.Model, true ) )
		};
	}
}
