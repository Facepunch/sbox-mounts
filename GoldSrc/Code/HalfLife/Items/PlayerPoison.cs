using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

internal sealed class PoisonExposure( Scene scene ) : GameObjectSystem<PoisonExposure>( scene ), Component.IDamageable.IEvents
{
	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent hit )
	{
		if ( !Networking.IsHost || hit.Cancelled || hit.DamageInfo is not EntityDamage damage ) return;
		var poison = damage.Tags.Has( "poison" );
		var gas = damage.Tags.Has( "nervegas" );
		if ( !(poison || gas) || !hit.Victim.IsValid() || !damage.Weapon.IsValid() ||
			damage.Weapon.GetComponent<MapEntity>()?.Map?.SourceMount is not HalfLifeMount ||
			!hit.Victim.GetComponent<PlayerController>().IsValid() ) return;

		hit.Victim.GetOrAddComponent<PlayerPoison>().Expose( poison, gas );
	}
}

[Hide]
public sealed class PlayerPoison : Component
{
	int _poison, _gas;
	TimeUntil _nextTick;

	internal void Expose( bool poison, bool gas )
	{
		if ( poison ) _poison = 6;
		if ( gas ) _gas = 3;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || _nextTick > 0 ) return;
		if ( GetComponent<PlayerController>() is not { IsValid: true } player ||
			MapState.PlayerVitals( player ) is not { Health: > 0 } vitals ) { Destroy(); return; }

		_nextTick = 2;
		Tick( ref _gas, 3 );
		if ( _poison > 0 )
		{
			vitals.OnDamage( new DamageInfo( 2, GameObject, GameObject ) );
			if ( !IsValid ) return;
			Tick( ref _poison, 6 );
		}
		if ( _gas == 0 && _poison == 0 ) Destroy();
	}

	void Tick( ref int remaining, int total )
	{
		if ( remaining == 0 ) return;
		if ( remaining <= total - 2 && GetComponent<PlayerItems>() is { Antidotes: > 0 } items )
		{
			items.Antidotes--;
			GetComponent<HevSuit>()?.QueueReport( "!HEV_HEAL4", 0 );
			remaining = 0;
		}
		else remaining--;
	}
}
