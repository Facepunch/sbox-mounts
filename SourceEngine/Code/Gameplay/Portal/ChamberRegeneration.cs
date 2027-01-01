using System;

namespace Source1.Portals;

/// <summary>Portal restores one point per Source tick after a second out of danger.</summary>
[Hide]
public sealed class ChamberRegeneration : Component, Component.IDamageable.IEvents
{
	const float RecoveryDelay = 1f;
	const float SourceTick = 0.015f;
	readonly Dictionary<GameObject, float> _nextHeal = [];

	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent hit )
	{
		if ( !Networking.IsHost || hit.AcceptedDamage <= 0 || hit.Cancelled ) return;
		if ( !hit.Victim.GetComponent<PlayerController>().IsValid() ) return;
		_nextHeal[hit.Victim] = Time.Now + RecoveryDelay;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || _nextHeal.Count == 0 ) return;
		foreach ( var (player, next) in _nextHeal )
		{
			if ( Time.Now <= next ) continue;
			var health = Npcs.HealthOf( player );
			if ( health is not { Health: > 0 } || health.Health >= health.MaxHealth )
			{
				_nextHeal.Remove( player );
				continue;
			}

			// Keep the fractional tick when the host runs at a different rate.
			var points = 1 + (int)((Time.Now - next) / SourceTick);
			health.Health = Math.Min( health.MaxHealth, health.Health + points );
			_nextHeal[player] = next + points * SourceTick;
		}
	}

	protected override void OnDisabled() => _nextHeal.Clear();
}
