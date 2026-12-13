using Button = Sandbox.Mapping.Button;

namespace Quake;

[Hide]
public sealed class ButtonContact : Component, Component.ITriggerListener
{
	[Property] public Button Button { get; set; }

	private Collider field;
	private readonly List<Collider> touching = [];

	void ITriggerListener.OnTriggerEnter( Collider self, Collider other )
	{
		if ( Networking.IsHost && Button.IsValid() && other.IsValid() && other.GetComponentInParent<PlayerController>() is { } player )
		{
			field = self;
			Button.TurnOn( player.GameObject );
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !field.IsValid() || !Button.IsValid() || Button.IsOn || Button.IsAnimating ) return;
		touching.Clear();
		field.GetTouching( touching );
		foreach ( var other in touching )
		{
			if ( !other.IsValid() || other.GetComponentInParent<PlayerController>() is not { } player ) continue;
			Button.TurnOn( player.GameObject );
			return;
		}
		field = null;
	}
}

[Hide]
public class ShootableButton : Component, Component.IDamageable
{
	[Property] public Button Button { get; set; }
	[Property] public float Threshold { get; set; }
	private float damage;

	protected virtual bool Accepts( DamageInfo hit ) => true;

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || !Button.IsValid() || Button.IsOn || Button.IsAnimating || hit.Damage <= 0 || !Accepts( hit ) ) return;
		damage += DamageRules.FromAttacker( hit.Damage, hit.Attacker );
		if ( damage < Threshold ) return;
		damage = 0;
		Button.TurnOn( hit.Attacker );
	}
}
