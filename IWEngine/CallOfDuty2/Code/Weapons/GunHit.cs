using Sandbox.Npcs;

namespace CallOfDuty2;

/// <summary>What a bullet does to whatever it hits.</summary>
static class GunHit
{
	/// <summary>Marks damage from a hit in the head, and from the end of a gun.</summary>
	internal const string HeadTag = "cod2_head", MeleeTag = "cod2_melee";
	/// <summary>How hard bullets push a body, in mass times speed. Rifles hit harder.</summary>
	const float BodyPush = 4000, HeavyBodyPush = 8000;
	/// <summary>How close a bullet has to go by someone's head to be heard.</summary>
	const float WhizzReach = 90;
	const string Head = "Head";

	public static GunTracer Tracer => new( "gfx/misc/tracer" );

	/// <summary>What the weapons call the part of the body that goes with a bone. Left and right count the same.</summary>
	static string PartOf( string bone ) => bone switch
	{
		"j_neck" => "Neck",
		"j_spine4" => "TorsoUpper",
		"j_mainroot" => "TorsoLower",
		"j_shoulder_le" or "j_shoulder_ri" => "LeftArmUpper",
		"j_elbow_le" or "j_elbow_ri" => "LeftArmLower",
		"j_wrist_le" or "j_wrist_ri" => "LeftHand",
		"j_hip_le" or "j_hip_ri" => "LeftLegUpper",
		"j_knee_le" or "j_knee_ri" => "LeftLegLower",
		"j_ankle_le" or "j_ankle_ri" => "LeftFoot",
		_ => null
	};

	/// <summary>The part of the body that was hit, by the name that weapons have for it, or null.</summary>
	public static string PlaceOf( Hitbox hitbox )
	{
		if ( hitbox?.Bone?.Name?.ToLowerInvariant() is not { } bone ) return null;
		// Those from elsewhere only say where their head is
		return bone == "j_head" ? Head : PartOf( bone ) ?? (hitbox.Tags.Has( "head" ) ? Head : null);
	}

	public static bool IsHead( string place ) => place == Head;

	/// <summary>How hard a bullet pushes what it hit.</summary>
	/// <param name="others">What it does to anything that isn't a body.</param>
	public static float PushOn( GameObject target, GunKind kind, float others ) =>
		target.IsValid() && (target.GetComponentInParent<BaseNpc>().IsValid() || target.GetComponentInParent<ModelPhysics>().IsValid()) ? kind.Weapon.IsRifle ? HeavyBodyPush : BodyPush : others;

	public static bool IsFlesh( GameObject target, Surface surface ) =>
		target.IsValid() && (target.GetComponentInParent<EnemySoldier>( true ).IsValid() || target.GetComponentInParent<PlayerController>( true ).IsValid()) || surface?.ResourceName?.Contains( "flesh", StringComparison.OrdinalIgnoreCase ) == true;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	/// <summary>Show and hear a bullet land.</summary>
	/// <param name="large">Rifles have bigger ones.</param>
	public static void Land( GameObject target, Surface surface, Vector3 at, Vector3 normal, Vector3 way, bool large )
	{
		if ( Application.IsDedicatedServer || Mount is not { IsMounted: true } mount ) return;
		if ( IsFlesh( target, surface ) )
		{
			Bleed( target, at, way, large );
			return;
		}
		var scene = target.IsValid() ? target.Scene : Game.ActiveScene;
		var (ground, size) = (MapFiller.GroundOf( target, surface ), large ? "bullet_large" : "bullet_small");
		mount.Sounds.PlayOn( size, ground, at );
		if ( mount.ImpactOf( $"{size}_normal", ground ) is { } stays ) EffectSystem.Play( scene, stays, at, normal );
		if ( mount.ImpactOf( $"{size}_reflect", ground ) is { } flies ) EffectSystem.Play( scene, flies, at, Vector3.Reflect( way, normal ) );
	}

	public static void Bleed( GameObject target, Vector3 at, Vector3 way, bool large )
	{
		if ( Application.IsDedicatedServer || Mount is not { IsMounted: true } mount ) return;
		mount.Sounds.PlayAt( large ? "bullet_large_flesh" : "bullet_small_flesh", at );
		EffectSystem.Play( target.IsValid() ? target.Scene : Game.ActiveScene, mount.ImpactOf( "bullet_small_normal", "flesh" ), at, -way );
	}

	/// <summary>Hear a bullet that just missed.</summary>
	public static void Whizz( Scene scene, PlayerController shooter, Vector3 from, Vector3 to )
	{
		if ( Application.IsDedicatedServer || !scene.Camera.IsValid() ) return;
		var ear = scene.Camera.WorldPosition;
		var way = to - from;
		float length = way.Length;
		if ( length < 1 ) return;
		float along = Math.Clamp( Vector3.Dot( ear - from, way / length ), 0, length );
		var near = from + way / length * along;
		if ( along > 200 && along < length - 1 && near.Distance( ear ) < WhizzReach ) Mount?.Sounds?.PlayAt( "whizby", near );
	}

	/// <summary>Get the pictures of a gun's effects ready, or its first shot wouldn't show any.</summary>
	public static void Prepare( GunKind kind )
	{
		if ( Mount is not { Pictures: { } pictures } mount ) return;
		foreach ( var effect in new[] { kind.Weapon.ViewFlash, kind.Weapon.WorldFlash, kind.Weapon.Shell, mount.ImpactOf( "bullet_small_normal", "flesh" ), mount.ImpactOf( "bullet_small_normal", "default" ), mount.ImpactOf( "bullet_large_normal", "default" ), mount.ImpactOf( "grenade_explode", "default" ) } ) pictures.Prepare( effect );
		pictures.Get( Tracer.Picture );
	}
}
