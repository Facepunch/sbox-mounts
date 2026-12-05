using System;
using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class MorphineHealing : Component
{
	const float Interval = 0.1f;
	const int HealPerTick = 5;
	Component.IDamageable _patient;
	int _remaining;
	TimeUntil _nextTick;

	internal void Begin( int amount )
	{
		_patient = MapState.PlayerVitals( GetComponent<PlayerController>() );
		_remaining = amount;
		_nextTick = Interval;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || _nextTick > 0 ) return;
		if ( _patient is { Health: > 0 } patient && patient.Health < patient.MaxHealth )
		{
			var heal = Math.Min( HealPerTick, _remaining );
			patient.Health = MathF.Min( patient.Health + heal, patient.MaxHealth );
			_remaining -= heal;
			if ( _remaining > 0 && patient.Health < patient.MaxHealth )
			{
				_nextTick = Interval;
				return;
			}
		}
		Destroy();
	}
}
