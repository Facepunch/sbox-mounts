namespace BlackOps2;

/// <summary>What a bullet does to a body, and how guns look when they fire.</summary>
static class GunHit
{
	/// <summary>The game's hit locations by the limb that was hit. Left and right count the same.</summary>
	static (string Bone, int Location)[] Locations => [("j_head", Head), ("j_neck", Neck), ("j_spine", 4), ("j_mainroot", 6), ("j_shoulder", 7), ("j_elbow", 9), ("j_wrist", 11), ("j_hip", 13), ("j_knee", 15), ("j_ankle", 17)];
	const int Head = 2, Neck = 3;

	const float BloodScale = 0.6f, BleedTime = 0.12f;
	const string BloodPrefab = "entities/particles/fx_blood_spray.prefab";
	const string BulletBlood = "impacts/fx_flesh_hit", KnifeBlood = "impacts/fx_flesh_hit_knife_mp";

	public static int LocationOf( Hitbox hitbox )
	{
		if ( hitbox is null ) return 0;
		var bone = hitbox.Bone?.Name ?? "";
		foreach ( var (start, location) in Locations )
			if ( bone.StartsWith( start, StringComparison.OrdinalIgnoreCase ) ) return location;
		return hitbox.Tags.Has( "head" ) ? Head : 0;
	}

	/// <summary>How hard bullets push a body, in mass times speed. Shotguns and rifles with a bolt hit harder.</summary>
	const float BodyPush = 4000, HeavyBodyPush = 8000;

	/// <summary>How hard a bullet pushes what it hit.</summary>
	/// <param name="others">What it does to anything that isn't a body.</param>
	public static float PushOn( GameObject target, GunKind kind, float others )
	{
		if ( !target.IsValid() ) return others;
		int pellets = Math.Max( 1, kind.Weapon.ShotCount );
		float push = pellets > 1 || kind.Weapon.BoltAction ? HeavyBodyPush : BodyPush;
		// Only the pellet that kills counts for the living, but on a body they all do
		if ( target.GetComponentInParent<Sandbox.Npcs.BaseNpc>().IsValid() ) return push;
		return target.GetComponentInParent<ModelPhysics>().IsValid() ? push / pellets : others;
	}

	/// <summary>Say where a hit was, which decides what it pays.</summary>
	internal const string HeadTag = "bo2_head", NeckTag = "bo2_neck", TorsoTag = "bo2_torso", KnifeTag = "bo2_knife",
		RightArmTag = "bo2_arm_ri", LeftArmTag = "bo2_arm_le", RightLegTag = "bo2_leg_ri", LeftLegTag = "bo2_leg_le";

	/// <summary>How much harder or softer a gun hits there than anywhere else.</summary>
	public static float ScaleAt( Formats.ZoneWeapon gun, int location ) => location > 0 && location < gun.LocationDamage.Length ? gun.LocationDamage[location] : 1;

	public static void Mark( TagSet tags, int location, Hitbox hitbox )
	{
		bool right = hitbox?.Bone?.Name.EndsWith( "_ri" ) == true;
		if ( location is >= 7 and <= 12 ) tags.Add( right ? RightArmTag : LeftArmTag );
		if ( location is >= 13 and <= 18 ) tags.Add( right ? RightLegTag : LeftLegTag );
		if ( location is Head or Neck ) tags.Add( Gun.HeadshotTag );
		if ( location switch { Head => HeadTag, Neck => NeckTag, >= 4 and <= 6 => TorsoTag, _ => null } is { } tag ) tags.Add( tag );
	}

	public static bool IsFlesh( GameObject target, Surface surface ) =>
		target.IsValid() && target.GetComponentInParent<Zombie>( true ).IsValid() || surface?.ResourceName?.Contains( "flesh", StringComparison.OrdinalIgnoreCase ) == true;

	public static void Bleed( SoundLibrary sounds, GameObject target, Vector3 position, Vector3 direction, bool large, bool loud, bool knife = false )
	{
		if ( Application.IsDedicatedServer ) return;
		Stain( target, position, direction, large, knife );
		if ( loud ) sounds.PlayAt( large ? "prj_bullet_impact_large_flesh" : "prj_bullet_impact_small_flesh", position );
		if ( !loud || EffectSystem.Play( target.IsValid() ? target.Scene : Game.ActiveScene, knife ? KnifeBlood : BulletBlood, position, -direction ) is not null ) return;
		// Only Sandbox has this one
		if ( GameObject.GetPrefab( BloodPrefab ) is not { } prefab ) return;
		var blood = prefab.Clone( new CloneConfig { Transform = new Transform( position, Rotation.LookAt( -direction ), BloodScale ), StartEnabled = false } );
		blood.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		// It's made to bleed until someone stops it
		foreach ( var emitter in blood.GetComponentsInChildren<ParticleEmitter>( true ) )
		{
			emitter.Loop = false;
			emitter.Duration = BleedTime;
		}
		blood.AddComponent<TemporaryEffect>().DestroyAfterSeconds = BleedTime + 1;
		blood.Enabled = true;
	}

	/// <summary>How wide the blood is that a hit leaves on a body.</summary>
	const float SmallStain = 5, LargeStain = 7, KnifeStain = 9;

	static void Stain( GameObject target, Vector3 position, Vector3 direction, bool large, bool knife )
	{
		if ( !target.IsValid() ) return;
		var body = target.GetComponentInParent<Zombie>( true ) is { } zombie ? zombie.Figure : target.GetComponentInParent<ModelPhysics>()?.Renderer;
		BloodStains.Add( body, position, direction, (knife ? KnifeStain : large ? LargeStain : SmallStain) * Game.Random.Float( 0.8f, 1.3f ) );
	}

	/// <summary>Get the pictures of a gun's effects ready, or its first shot wouldn't show any.</summary>
	public static void Prepare( GunKind kind )
	{
		if ( Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount { Pictures: { } pictures } ) return;
		var gun = kind.Weapon;
		foreach ( var effect in new[] { gun.ViewFlash, gun.WorldFlash, gun.ViewBrass, gun.WorldBrass, gun.ExplosionEffect, gun.TrailEffect, BulletBlood, KnifeBlood } ) pictures.Prepare( effect );
		if ( kind.Tracer is { } tracer ) pictures.Get( tracer.Material );
	}

	/// <summary>The flash of an upgraded gun is over within a frame or two of the game, too short to see at higher frame rates.</summary>
	const float UpgradedFlashTime = 0.045f;
	public static float FlashTime( GunKind kind ) => kind.Upgraded ? UpgradedFlashTime : 0;

	/// <summary>Ray guns are green, or red once upgraded, and other upgraded guns flash purple.</summary>
	public static Color? FlashColor( GunKind kind )
	{
		if ( kind.IsRayGun ) return kind.Upgraded ? new Color( 1, 0.25f, 0.2f ) : new Color( 0.3f, 1, 0.35f );
		// Not a conditional, as that takes null for the name of a color
		if ( kind.Upgraded ) return new Color( 0.6f, 0.35f, 1 );
		return null;
	}
}
