namespace ModernWarfareTwo;

/// <summary>What a bullet does to whatever it hits.</summary>
static class GunHit
{
	/// <summary>The game's hit locations by the limb that was hit. Left and right count the same. Sandbox's own bodies have other names.</summary>
	static (string Bone, int Location)[] Locations => [("j_head", Head), ("j_neck", Neck), ("j_spine", 4), ("j_mainroot", 5), ("j_shoulder", 6), ("j_elbow", 8), ("j_wrist", 10), ("j_hip", 12), ("j_knee", 14), ("j_ankle", 16),
		("head", Head), ("neck", Neck), ("spine", 4), ("pelvis", 5), ("clavicle", 6), ("arm_upper", 6), ("arm_lower", 8), ("hand", 10), ("leg_upper", 12), ("leg_lower", 14), ("ankle", 16)];
	const int Head = 2, Neck = 3;

	/// <summary>Marks damage from a hit in the head, and from a knife.</summary>
	internal const string HeadTag = "mw2_head", MeleeTag = "mw2_melee";
	/// <summary>How close a bullet has to go by someone's head to be heard.</summary>
	const float WhizzReach = 90;

	const float BleedTime = 0.12f;
	const string BloodPrefab = "entities/particles/fx_blood_spray.prefab";
	const string BodyHit = "impacts/flesh_hit_body_nonfatal", HeadHit = "impacts/flesh_hit_head_fatal_exit";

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

	/// <summary>How much harder or softer a gun hits there than anywhere else.</summary>
	public static float ScaleAt( Formats.ZoneWeapon gun, int location ) => location > 0 && location < gun.LocationDamage.Length && gun.LocationDamage[location] is > 0 and var scale ? scale : 1;

	public static bool IsHead( int location ) => location is Head or Neck;

	public static bool IsFlesh( GameObject target, Surface surface ) => target.IsValid() && (target.GetComponentInParent<Sandbox.Npcs.BaseNpc>( true ).IsValid() || target.GetComponentInParent<PlayerController>().IsValid())
		|| surface?.ResourceName?.Contains( "flesh", StringComparison.OrdinalIgnoreCase ) == true;

	/// <summary>Show and play what a bullet does to the ground or a wall.</summary>
	/// <returns>False when the game has nothing for it.</returns>
	public static bool Strike( Scene scene, GameMount mount, int row, Surface surface, Vector3 at, Vector3 normal, bool loud )
	{
		var ground = Ground.Of( surface );
		var size = row switch { Ground.Small => "small", Ground.Piercing => "ap", _ => "large" };
		if ( loud ) mount.Sounds.PlayAt( mount.Sounds.FirstOf( $"bullet_{size}_{ground}", $"bullet_large_{ground}", $"bullet_small_{ground}", $"bullet_{size}_concrete", "bullet_large_concrete" ), at );
		return EffectSystem.Play( scene, Ground.EffectOf( mount, row, ground ), at, normal ) is not null;
	}

	public static void Bleed( SoundLibrary sounds, GameObject target, Vector3 position, Vector3 direction, bool large, bool loud, bool head )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( loud ) sounds.PlayAt( head ? sounds.FirstOf( "bullet_impact_headshot", "bullet_large_flesh" ) : sounds.FirstOf( large ? "bullet_large_flesh" : "bullet_small_flesh", "bullet_large_flesh" ), position );
		if ( !loud || EffectSystem.Play( target.IsValid() ? target.Scene : Game.ActiveScene, head && EffectSystem.Has( HeadHit ) ? HeadHit : BodyHit, position, -direction ) is not null ) return;
		// Only Sandbox has this one
		if ( GameObject.GetPrefab( BloodPrefab ) is not { } prefab ) return;
		var blood = prefab.Clone( new CloneConfig { Transform = new Transform( position, Rotation.LookAt( -direction ), 0.6f ), StartEnabled = false } );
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

	/// <summary>Hear a bullet that just missed.</summary>
	public static void Whizz( Scene scene, Vector3 from, Vector3 to )
	{
		if ( Application.IsDedicatedServer || !scene.Camera.IsValid() ) return;
		var ear = scene.Camera.WorldPosition;
		var way = to - from;
		float length = way.Length;
		if ( length < 1 ) return;
		float along = Math.Clamp( Vector3.Dot( ear - from, way / length ), 0, length );
		var near = from + way / length * along;
		if ( along > 200 && along < length - 1 && near.Distance( ear ) < WhizzReach ) (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds?.PlayAt( "whizby", near );
	}

	/// <summary>Show and hear a bullet land, whatever it hit.</summary>
	public static void Land( Scene scene, GunKind kind, GameObject target, Surface surface, Vector3 at, Vector3 normal, Vector3 way, bool head )
	{
		if ( Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount { Sounds: { } sounds } mount ) return;
		if ( IsFlesh( target, surface ) ) Bleed( sounds, target, at, way, kind.HitRow != Ground.Small, true, head );
		else Strike( scene, mount, kind.HitRow, surface, at, normal, true );
	}

	/// <summary>Get the pictures of a gun's effects ready, or its first shot wouldn't show any.</summary>
	public static void Prepare( GunKind kind )
	{
		if ( Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount { Pictures: { } pictures } mount ) return;
		var gun = kind.Weapon;
		foreach ( var effect in new[] { gun.ViewFlash, gun.WorldFlash, gun.ViewBrass, gun.WorldBrass, gun.ExplosionEffect, gun.TrailEffect, BodyHit, HeadHit } ) pictures.Prepare( effect );
		int row = kind.Launches ? kind.Lobs ? Ground.Grenade : Ground.Rocket : kind.HitRow;
		if ( row < mount.Impacts.Length ) foreach ( var effect in mount.Impacts[row] ) pictures.Prepare( effect );
		if ( kind.Tracer is { } tracer ) pictures.Get( tracer.Material );
	}
}
