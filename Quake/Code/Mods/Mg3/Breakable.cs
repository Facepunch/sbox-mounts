namespace Quake.Mods.Mg3;

[Hide]
public sealed class Breakable : Component, Component.IDamageable
{
	private float remaining;

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || hit.Damage <= 0 ) return;
		if ( DamageRules.FromAttacker( hit.Damage, hit.Attacker ) >= 10000 )
			GameObject.Destroy();
		else
			remaining = 1;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || remaining <= 0 ) return;
		var step = System.MathF.Min( remaining, Time.Delta );
		WorldPosition += Vector3.Down * (20 * step);
		remaining -= step;
	}
}
