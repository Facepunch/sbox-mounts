namespace IWEngine;

/// <summary>Something that explosions reach in a way of its own.</summary>
interface IBlastTarget
{
	/// <summary>The part of it that has to be in sight, as a foot can be behind a pebble when the rest isn't. Null for the middle of whatever is around it.</summary>
	Vector3? Middle => null;
	/// <summary>What doesn't cover it, when that isn't everything it belongs to.</summary>
	GameObject Whole => null;
}

/// <summary>What explosions do to everyone around, on the host.</summary>
static class Blasts
{
	const float BlastPush = 26000, LimbSpeed = 350, PlayerWidth = 32, PlayerHeight = 64;

	/// <summary>Hurt everything around, less further out.</summary>
	/// <param name="source">What explodes, which doesn't cover anyone.</param>
	/// <param name="selfFades">Whoever did it gets hurt even less further out.</param>
	/// <param name="except">Who was hurt by it already.</param>
	/// <param name="extra">What some get on top, however far they are.</param>
	/// <param name="after">What else happens to those who were hurt.</param>
	public static void Hurt( float radius, float most, float edge, Vector3 at, GameObject source, GameObject attacker, GameObject weapon, float mostSelfDamage, bool selfFades = false, Component.IDamageable except = null,
		Func<Component.IDamageable, float> extra = null, Action<Component.IDamageable> after = null )
	{
		var scene = source.IsValid() ? source.Scene : Game.ActiveScene;
		var reached = new HashSet<Component.IDamageable>();
		if ( except is not null ) reached.Add( except );
		foreach ( var thing in scene.FindInPhysics( new Sphere( at, radius ) ) )
		{
			if ( thing.GetComponentInParent<Component.IDamageable>() is not { } victim )
			{
				// Limbs of those who died before
				if ( thing.GetComponentInParent<ModelPhysics>().IsValid() && thing.GetComponent<Rigidbody>() is { } limb )
					limb.Velocity += (limb.WorldPosition - at).Normal * LimbSpeed * (1 - MathF.Min( 1, limb.WorldPosition.Distance( at ) / radius ));
				continue;
			}
			if ( reached.Contains( victim ) ) continue;
			var target = victim as IBlastTarget;
			bool self = attacker.IsValid() && thing.Root == attacker.Root;
			// What players carry counts as a part of them, which would make them far too big
			var bounds = thing.GetComponentInParent<PlayerController>() is { } player ? BBox.FromPositionAndSize( player.WorldPosition + Vector3.Up * PlayerHeight / 2, new Vector3( PlayerWidth, PlayerWidth, PlayerHeight ) ) : thing.GetBounds();
			var center = target?.Middle ?? bounds.Center;
			float distance = MathF.Min( radius, at.Distance( bounds.ClosestPoint( at ) ) );
			var sight = scene.Trace.Ray( at, center );
			if ( source.IsValid() ) sight = sight.IgnoreGameObjectHierarchy( source );
			var cover = sight.IgnoreGameObjectHierarchy( target?.Whole ?? thing.Root ).IgnoreDynamic().IgnoreKeyframed().WithoutTags( "playerclip" ).Run();
			if ( cover.Hit ) continue;
			reached.Add( victim );
			float amount = MathX.Lerp( most, edge, distance / radius );
			amount += extra?.Invoke( victim ) ?? 0;
			if ( self ) amount = MathF.Min( amount, mostSelfDamage ) * (selfFades ? 1 - distance / radius : 1);
			var damage = new DamageInfo { Damage = amount, Attacker = attacker, Weapon = weapon, Origin = at, Position = center, Impulse = (center - at).Normal * BlastPush };
			damage.Tags.Add( "explosion" );
			victim.OnDamage( damage );
			after?.Invoke( victim );
		}
	}
}
