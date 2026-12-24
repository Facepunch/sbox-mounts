namespace CrazyTaxi;

/// <summary>
/// On the traffic's cars: says when something runs into one, and while it pushes, and when a blast or a shot gets it. They're
/// no free bodies, so s&box only passes them over blasts as things that take damage.
/// </summary>
public sealed class CrazyTaxiBumper : Component, Component.ICollisionListener, Component.IDamageable
{
	internal Action<Sandbox.Collision, bool> Hit;
	internal Action<DamageInfo> Hurt;

	void IDamageable.OnDamage( in DamageInfo damage ) => Hurt?.Invoke( damage );

	/// <summary>What touches it that didn't ask to hear of that every step, which is what tells how hard it pushes.</summary>
	readonly HashSet<Rigidbody> _asked = new();

	void ICollisionListener.OnCollisionStart( Sandbox.Collision collision )
	{
		if ( Of( collision.Other ) is { CollisionUpdateEventsEnabled: false } body )
		{
			body.CollisionUpdateEventsEnabled = true;
			_asked.Add( body );
		}
		Hit?.Invoke( collision, true );
	}

	void ICollisionListener.OnCollisionUpdate( Sandbox.Collision collision ) => Hit?.Invoke( collision, false );

	void ICollisionListener.OnCollisionStop( CollisionStop collision )
	{
		if ( Of( collision.Other ) is { } body && _asked.Remove( body ) ) body.CollisionUpdateEventsEnabled = false;
	}

	protected override void OnDisabled()
	{
		foreach ( var body in _asked ) if ( body.IsValid() ) body.CollisionUpdateEventsEnabled = false;
		_asked.Clear();
	}

	static Rigidbody Of( CollisionSource other ) => other.GameObject.IsValid() ? other.GameObject.GetComponentInParent<Rigidbody>() : null;
}
