namespace Source1.Bgt;

[Hide]
public sealed class FlameExposure : Component
{
	[Sync( SyncFlags.FromHost )] bool Burning { get; set; }
	float _heat;
	TimeUntil _cooldown, _expires, _nextTick;
	GameObject _attacker, _weapon, _flames;

	internal static void OnHit( IDamageable.DamageEvent hit, GameObject source, bool accumulateHeat = false )
	{
		if ( !Networking.IsHost || hit.AcceptedDamage <= 0 || hit.DamageInfo.Weapon != source || hit.DamageInfo.Tags.Contains( "afterburn" ) ) return;
		if ( !Npcs.IsCharacter( hit.Victim ) || Npcs.HealthOf( hit.Victim ) is not { Health: > 0 } ) return;
		var exposure = hit.Victim.GetComponent<FlameExposure>();
		if ( !exposure.IsValid() )
		{
			exposure = hit.Victim.AddComponent<FlameExposure>();
			hit.Victim.Network.Refresh( exposure );
		}
		exposure.Ignite( hit.Instigator, source, accumulateHeat );
	}

	void Ignite( GameObject attacker, GameObject weapon, bool accumulateHeat )
	{
		if ( accumulateHeat )
		{
			if ( Burning ) return;
			_heat += 0.1f;
			_cooldown = 0.8f;
			if ( _heat < 0.4f ) return;
		}
		_attacker = attacker;
		_weapon = weapon;
		_expires = 60;
		if ( Burning ) return;
		_nextTick = 0;
		Burning = true;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( !Burning )
		{
			if ( _heat > 0 && _cooldown <= 0 )
				_heat = System.MathF.Max( 0, _heat - Time.Delta );
			return;
		}

		var health = Npcs.HealthOf( GameObject );
		if ( _expires <= 0 || health is not { Health: > 0 } || SourceWaterMap.IsUnderwater( Scene, Npcs.CapturePoint( GameObject ) ) )
		{
			Burning = false;
			_heat = 0;
			_attacker = _weapon = null;
			return;
		}
		if ( _nextTick > 0 ) return;
		_nextTick = 0.5f;
		var hit = new DamageInfo( 4, _attacker.IsValid() ? _attacker : null, _weapon.IsValid() ? _weapon : null ) { Position = WorldPosition };
		hit.Tags.Add( "burn" );
		hit.Tags.Add( "afterburn" );
		health.OnDamage( hit );
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Burning == _flames.IsValid() ) return;
		if ( !Burning ) { StopFlames(); return; }
		var renderer = GetComponent<PlayerController>()?.Renderer ?? GetComponentInChildren<SkinnedModelRenderer>();
		if ( renderer.IsValid() ) _flames = MountedEffects.Attach( "burning_character", renderer.GameObject, "bgt" );
	}

	void StopFlames()
	{
		if ( _flames.IsValid() ) ITemporaryEffect.DisableLoopingEffects( _flames );
		_flames = null;
	}

	protected override void OnDisabled() => StopFlames();
}
