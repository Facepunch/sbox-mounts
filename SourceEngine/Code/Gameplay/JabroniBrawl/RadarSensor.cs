namespace Source1.JabroniBrawl;

public sealed class RadarSensor : Projectile, Component.IPressable
{
	internal const float ScanRange = 800;
	internal const int Samples = 180;
	const float ScanInterval = 0.75f;
	const float JamDuration = 10;
	const float PickupRange = 80;

	[Sync( SyncFlags.FromHost )] public bool Deployed { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Jammed { get; private set; }
	[Sync( SyncFlags.FromHost )] internal Vector3[] Outline { get; private set; }
	[Sync( SyncFlags.FromHost )] internal Vector3[] Contacts { get; private set; }
	[Sync( SyncFlags.FromHost )] internal Vector3[] HiddenContacts { get; private set; }
	GameObject _surface;
	Transform _surfacePose;
	Vector3 _lastOutlineOrigin;
	TimeUntil _nextScan;
	TimeUntil _jamEnds;

	protected override float Gravity => 320;
	protected override float Lifetime => float.PositiveInfinity;
	protected override Rotation NextRotation() => WorldRotation;
	internal override SceneTrace FlightHull( SceneTrace trace ) => trace.Size( Vector3.One * 8 );

	protected override void Hit( SceneTraceResult contact )
	{
		if ( contact.HasTag( "source1_sky" ) || contact.StartedSolid )
		{
			GameObject.Destroy();
			return;
		}

		contact = ConfirmContactFace( contact );
		var pose = SnapToContact( contact, 0.6f );
		_surface = contact.GameObject;
		if ( _surface.IsValid() ) _surfacePose = _surface.WorldTransform.ToLocal( pose );

		var collision = GameObject.AddComponent<BoxCollider>();
		collision.Scale = Vector3.One * 8;
		collision.Static = true;
		GameObject.Network.Refresh( collision );
		Deployed = true;
	}

	protected override bool Simulate()
	{
		if ( Jammed && _jamEnds <= 0 )
		{
			Jammed = false;
			_nextScan = 0;
		}

		if ( !Deployed ) return true;
		if ( _surface is not null && !_surface.IsValid() )
		{
			GameObject.Destroy();
			return false;
		}
		if ( _surface.IsValid() ) WorldTransform = _surface.WorldTransform.ToWorld( _surfacePose );
		if ( _nextScan <= 0 )
		{
			_nextScan = ScanInterval;
			Scan();
		}
		return false;
	}

	void Scan()
	{
		var origin = WorldPosition;
		if ( Outline is null || origin.DistanceSquared( _lastOutlineOrigin ) > 0.01f )
		{
			var outline = new Vector3[Samples];
			for ( var i = 0; i < outline.Length; i++ )
			{
				var direction = Rotation.FromYaw( 90 - i * 2 ).Forward;
				var trace = ScanTrace( origin, origin + direction * ScanRange ).WithoutTags( "player", "npc" ).Run();
				outline[i] = trace.EndPosition - origin;
			}
			Outline = outline;
			_lastOutlineOrigin = origin;
		}

		if ( Jammed ) return;
		var contacts = new List<Vector3>();
		var hidden = new List<Vector3>();
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.GameObject == Attacker || Npcs.HealthOf( player.GameObject ) is not { Health: > 0 } ) continue;
			var point = player.WorldPosition + Vector3.Up * (player.CurrentHeight * 0.5f);
			if ( point.DistanceSquared( origin ) > ScanRange * ScanRange ) continue;
			var blocked = ScanTrace( origin, point ).IgnoreGameObjectHierarchy( player.GameObject ).Run().Hit;
			(blocked ? hidden : contacts).Add( point - origin );
		}

		Contacts = [.. contacts];
		HiddenContacts = [.. hidden];
	}

	SceneTrace ScanTrace( Vector3 origin, Vector3 end )
		=> Scene.Trace.Ray( origin, end ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "projectile" );

	internal void Jam( float duration = JamDuration )
	{
		if ( !Networking.IsHost ) return;
		if ( duration > _jamEnds ) _jamEnds = duration;
		if ( Jammed ) return;
		Jammed = true;
		Contacts = [];
		HiddenContacts = [];
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Application.IsDedicatedServer && Deployed && Attacker?.GetComponent<PlayerController>() is { IsProxy: false, UseCameraControls: true } )
			RadarDisplay.Ensure( Scene );
	}

	bool IPressable.CanPress( IPressable.Event e ) => Deployed && e.Source.GameObject == Attacker;

	bool IPressable.Press( IPressable.Event e )
	{
		Retrieve( e.Source.GameObject );
		return true;
	}

	[Rpc.Host]
	void Retrieve( GameObject user )
	{
		if ( !Deployed || user != Attacker || !user.IsValid() ) return;
		var player = user.GetComponent<PlayerController>();
		if ( !player.IsValid() || Rpc.Caller != Connection.Local && player.Network.Owner != Rpc.Caller ) return;
		if ( player.EyeTransform.Position.DistanceSquared( WorldPosition ) > PickupRange * PickupRange ) return;
		var inventory = user.GetComponent<BaseInventoryComponent>();
		if ( !inventory.IsValid() || !Weapon.IsValid() || inventory.GiveAmmo( Weapon.PrimaryAmmoType, 1 ) == 0 ) return;
		GameObject.Destroy();
	}
}
