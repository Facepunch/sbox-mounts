using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

[Hide]
public sealed class UnderwaterBreathing : Component
{
	private MapState _map;
	TimeUntil _next;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || _next > 0 ) return;
		_next = 0.2f;
		if ( !_map.IsValid() ) _map = GetComponent<MapState>();
		if ( !_map.IsValid() ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.Body.IsValid() && player.Body.Tags.Has( "noclip" ) ) continue;
			var breath = player.GetComponent<AirSupply>();
			if ( _map.IsSubmerged( player.EyePosition ) && _map.IsSubmerged( player.WorldPosition + Vector3.Up )
				&& _map.IsSubmerged( player.WorldPosition + Vector3.Up * (player.CurrentHeight * 0.5f) ) )
			{
				if ( !breath.IsValid() ) breath = player.GameObject.AddComponent<AirSupply>();
				breath.Submerge();
			}
			else if ( breath.IsValid() ) breath.Surface();
		}
	}
}

[Hide]
public sealed class AirSupply : Component
{
	TimeUntil _air = 12, _nextDamage, _nextRecovery;
	int _damage = 2;
	float _lostHealth;
	bool _underwater;

	internal void Refill() => _air = 12;

	internal void Submerge()
	{
		_underwater = true;
		if ( _air > 0 || _nextDamage > 0 ) return;
		if ( MapState.PlayerVitals( GetComponent<PlayerController>() ) is not { Health: > 0 } vitals ) return;
		_damage = System.Math.Min( 5, _damage + 1 );
		_nextDamage = 1;
		var before = vitals.Health;
		var hit = new DamageInfo( _damage, null, null );
		hit.Tags.Add( "drown" );
		vitals.OnDamage( hit );
		if ( IsValid && vitals is Component { IsValid: true } ) _lostHealth += System.Math.Max( 0, before - vitals.Health );
	}

	internal void Surface()
	{
		if ( _underwater && _air < 9 && Sandbox.Mounting.Directory.Get( "hl1" ) is HalfLifeMount mount )
			mount.NpcAudio.Emit( _air < 0 ? "player/pl_wade1.wav" : "player/pl_wade2.wav", GetComponent<PlayerController>() );
		_underwater = false;
		Refill();
		_damage = 2;
		if ( _lostHealth > 0 && _nextRecovery <= 0 && MapState.PlayerVitals( GetComponent<PlayerController>() ) is { Health: > 0 } vitals )
		{
			var restore = System.Math.Min( 10, _lostHealth );
			if ( vitals.Health < vitals.MaxHealth ) vitals.Health = System.Math.Min( vitals.MaxHealth, vitals.Health + restore );
			_lostHealth -= restore;
			_nextRecovery = 2;
		}
		if ( _lostHealth <= 0 ) Destroy();
	}
}
