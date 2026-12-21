using Door = Sandbox.Mapping.Door;

namespace Quake;

[Hide]
public sealed class ShootableDoor : Component, Component.IDamageable
{
	[Property] public Door Door { get; set; }
	[Property] public float Threshold { get; set; }

	private float damage;

	public void ResetDamage() => damage = 0;

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || hit.Damage <= 0 || !Door.IsValid() || Door.IsLocked || Door.State is Door.DoorState.Open or Door.DoorState.Opening ) return;
		damage += DamageRules.FromAttacker( hit.Damage, hit.Attacker );
		if ( damage < Threshold ) return;
		damage = 0;
		Door.Open( hit.Attacker );
	}
}
