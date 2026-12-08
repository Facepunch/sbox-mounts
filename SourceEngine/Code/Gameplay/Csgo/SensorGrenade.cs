using Sandbox.Npcs;

namespace Source1.Csgo;

[WeaponProjectile( Projectile.Kinds.CsgoSensor )]
public sealed class SensorGrenade : Projectile
{
	const float DetectionRadius = 1000;
	TimeUntil? _pulse;
	bool _pulsed;
	GameObject _indicator;
	protected override float Gravity => 320;

	protected override void Hit( SceneTraceResult contact )
	{
		if ( contact.HasTag( "source1_sky" ) ) { Expire(); return; }
		SnapToContact( contact, 1 );
		_pulse = 2;
		PlaySensor( false );
	}

	protected override void OnFixedUpdate()
	{
		if ( !_pulse.HasValue ) { base.OnFixedUpdate(); return; }
		if ( !Networking.IsHost || _pulse.Value > 0 ) return;
		if ( _pulsed ) { Expire(); return; }
		_pulsed = true;
		_pulse = 3;
		PlaySensor( true );
		if ( !Attacker.IsValid() ) return;
		var nearby = Scene.GetAllComponents<PlayerController>().Select( p => p.GameObject )
			.Concat( Scene.GetAllComponents<BaseNpc>().Select( n => n.GameObject ) );
		var targets = nearby.Where( IsTarget ).ToArray();
		if ( targets.Length == 0 ) return;
		using var recipient = Rpc.FilterInclude( Attacker.Network.Owner ?? Connection.Local );
		ShowContacts( targets );
	}

	bool IsTarget( GameObject target )
	{
		if ( target == Attacker || !BaseNpc.IsLiveTarget( target ) || Npcs.CapturePoint( target ).DistanceSquared( WorldPosition ) > DetectionRadius * DetectionRadius ) return false;
		return target.GetComponent<BaseNpc>()?.GetDisposition( Attacker ) != Disposition.Friendly;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySensor( bool pulse )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( pulse )
		{
			if ( _indicator.IsValid() ) _indicator.Destroy();
			MountedEffects.Spawn( "weapon_sensorgren_detonate", WorldTransform, MountName );
		}
		else _indicator = MountedEffects.Attach( "weapon_sensorgren_detlight", GameObject, MountName );
		if ( Sounds.Sound( pulse ? "Sensor.Detonate" : "Sensor.WarmupBeep", MountName ) is { } sound ) Sound.Play( sound, WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowContacts( GameObject[] targets )
	{
		if ( Application.IsDedicatedServer ) return;
		var outline = GameObject.AddComponent<HighlightOutline>( false );
		outline.OverrideTargets = true;
		outline.Targets = targets.Where( g => g.IsValid() ).SelectMany( g => g.GetComponentsInChildren<SkinnedModelRenderer>() ).Cast<Renderer>().ToList();
		outline.ObscuredColor = outline.Color = Color.Red;
		outline.Enabled = true;
	}
}
