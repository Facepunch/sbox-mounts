using Sandbox.Npcs;

namespace Source1.JabroniBrawl;

[Hide]
public sealed class PlacedJammer : Projectile, Component.IDamageable
{
	internal const string JammerModel = "models/weapons/jammer_placed.mdl";
	const float ArmDelay = 1.5f;
	const float JamRange = 300;
	const float JamRefresh = 0.5f;
	const string SoundPrefix = "JB.Projectile.Jammer.";

	[Sync( SyncFlags.FromHost )] public bool Armed { get; private set; }
	public float Health { get; private set; } = 1;
	public float MaxHealth => 1;

	GameObject _surface;
	Transform _surfacePose;
	TimeUntil _armAt;
	TimeUntil _nextJam;

	internal static void Place( GameObject owner, SceneTraceResult contact )
	{
		var rotation = Rotation.LookAt( contact.Normal ) * Rotation.FromPitch( 90 );
		var jammer = Spawn<PlacedJammer>( owner, Mount.GameId, contact.EndPosition + contact.Normal, Vector3.Zero,
			0, JamRange, JammerModel, rotation: rotation );
		if ( !jammer.IsValid() ) return;

		jammer._surface = contact.GameObject;
		if ( jammer._surface.IsValid() ) jammer._surfacePose = jammer._surface.WorldTransform.ToLocal( jammer.WorldTransform );
		jammer.Play( jammer.WorldPosition, "Placed" );
	}

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Networking.IsHost ) return;

		_armAt = ArmDelay;
		var hull = GameObject.AddComponent<BoxCollider>();
		hull.Scale = Vector3.One * 8;
		hull.Static = true;
		GameObject.Network.Refresh( hull );
	}

	protected override bool Simulate()
	{
		if ( Health <= 0 ) return false;
		if ( _surface is not null && !_surface.IsValid() )
		{
			Deactivate();
			return false;
		}
		if ( _surface.IsValid() ) WorldTransform = _surface.WorldTransform.ToWorld( _surfacePose );
		if ( !Armed )
		{
			if ( _armAt > 0 ) return false;
			Armed = true;
			Play( WorldPosition, "Activate" );
		}
		if ( _nextJam <= 0 )
		{
			_nextJam = Game.Random.Float( 0.1f, 0.3f );
			RefreshInterference();
		}
		return false;
	}

	void RefreshInterference()
	{
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			var target = player.GameObject;
			if ( IsAffected( target, Npcs.CapturePoint( target ) ) ) RadioJam.Apply( target, JamRefresh );
		}
		foreach ( var sensor in Scene.GetAllComponents<RadarSensor>() )
		{
			if ( sensor.Deployed && IsAffected( sensor.Attacker, sensor.WorldPosition ) ) sensor.Jam( JamRefresh );
		}
	}

	bool IsAffected( GameObject owner, Vector3 point )
	{
		if ( !owner.IsValid() || owner == Attacker || point.DistanceSquared( WorldPosition ) > Radius * Radius ) return false;
		// Sandbox has no player teams by default. Honor an NPC holder's faction when one is present.
		var npc = Attacker?.GetComponent<BaseNpc>();
		return !npc.IsValid() || npc.GetDisposition( owner ) != Disposition.Friendly;
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( Networking.IsHost && damage.Damage > 0 ) Deactivate();
	}

	void Deactivate()
	{
		if ( Health <= 0 ) return;
		Health = 0;
		Armed = false;
		Play( WorldPosition, "Deactivate" );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Play( Vector3 position, string action )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( SoundPrefix + action, Mount.GameId ) is { } sound ) Sound.Play( sound, position );
	}
}
