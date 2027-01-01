using Sandbox.Npcs;

namespace IWEngine.CallOfDuty;

/// <summary>What a bullet does to whatever it hits.</summary>
static class GunHit
{
	/// <summary>Marks damage from a hit in the head, and from the end of a gun.</summary>
	internal const string HeadTag = "cod_head", MeleeTag = "cod_melee";
	/// <summary>How hard bullets push a body, in mass times speed. Rifles hit harder.</summary>
	const float BodyPush = 4000, HeavyBodyPush = 8000;
	/// <summary>How close a bullet has to go by someone's head to be heard.</summary>
	const float WhizzReach = 90;
	const string Head = "bip01 head", Neck = "bip01 neck";

	public static GunTracer Tracer => new( $"textures/sfx/tracer{EffectPictures.Glow}", 2 );

	/// <summary>How much harder or softer hits are there than anywhere else, from the game's own table. Left and right count the same.</summary>
	static (string Bone, float Scale)[] Places =>
	[
		(Head, 1.5f), (Neck, 1.5f), ("bip01 spine2", 0.9f), ("bip01 spine1", 0.9f), ("bip01 spine", 0.8f), ("bip01 pelvis", 0.8f), ("bip01 # clavicle", 0.9f), ("bip01 # upperarm", 0.6f), ("bip01 # forearm", 0.5f),
		("bip01 # hand", 0.4f), ("bip01 # thigh", 0.6f), ("bip01 # calf", 0.5f), ("bip01 # foot", 0.4f), ("bip01 # toe", 0.4f)
	];

	/// <summary>The bone that was hit, without its side, or null.</summary>
	public static string PlaceOf( Hitbox hitbox )
	{
		if ( hitbox?.Bone?.Name?.ToLowerInvariant() is not { } bone ) return null;
		if ( bone.StartsWith( "bip01" ) ) return bone.Replace( " l ", " # " ).Replace( " r ", " # " );
		// Those from elsewhere only say where their head is
		return hitbox.Tags.Has( "head" ) ? Head : null;
	}

	public static bool IsHead( string place ) => place is Head or Neck;
	public static float ScaleAt( string place ) => place is null ? 1 : Places.Where( x => place.StartsWith( x.Bone ) ).Select( x => x.Scale ).DefaultIfEmpty( 1 ).First();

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
		if ( mount.ImpactOf( $"{size}_normal", ground ) is { } stays ) Effects.Play( scene, stays, at, normal );
		if ( mount.ImpactOf( $"{size}_reflect", ground ) is { } flies ) Effects.Play( scene, flies, at, Vector3.Reflect( way, normal ) );
	}

	public static void Bleed( GameObject target, Vector3 at, Vector3 way, bool large )
	{
		if ( Application.IsDedicatedServer || Mount is not { IsMounted: true } mount ) return;
		mount.Sounds.PlayAt( large ? "bullet_large_flesh" : "bullet_small_flesh", at );
		Effects.Play( target.IsValid() ? target.Scene : Game.ActiveScene, mount.ImpactOf( "bullet_small_normal", "flesh" ), at, -way );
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
		if ( kind.Weapon.IsFlamethrower ) EffectSystem.PrepareFlames( mount, Effects.Flames );
		else if ( kind.IsGrenade ) foreach ( var burst in new[] { Grenade.BurstOf( kind ), "artillery_explode" } ) pictures.Prepare( mount.ImpactOf( burst, "default" ) );
	}
}
