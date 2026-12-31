namespace ModernWarfareTwo;

/// <summary>One plane of an airstrike with its bomb. Every computer flies its own, and only the host's does damage.</summary>
[Hide]
public sealed class StrikePlane : Component
{
	// All of it is from the game's own script
	internal const float Height = 850, StealthHeight = 950;
	const float FastSpeed = 7000, StealthSpeed = 2000, PastTarget = 1500, BombSpeed = FastSpeed / 1.5f, BombFall = 800, BurstWait = 1, HurtWait = 0.5f, HurtTime = 0.75f;
	const float Radius = 512, MostDamage = 200, LeastDamage = 30, StealthRadius = 896, StealthMost = 300, StealthLeast = 50, StealthReach = 2600, Scatter = 512, ShakeReach = 1500, CloseBy = 5000;
	const int Hits = 12, StealthHits = 16;
	const string BombModel = "projectile_cbu97_clusterbomb", BurstEffect = "explosions/clusterbomb";

	/// <summary>Which reward it belongs to.</summary>
	internal string Kind { get; private set; }
	bool _axis;
	bool IsStealth => Kind == Streak.Stealth;
	float Speed => IsStealth ? StealthSpeed : FastSpeed;
	internal static float HalfWayOf( string kind ) => kind == Streak.Stealth ? 12000 : 24000;
	internal bool IsFlying => _age > 0;
	string PlaneModel => IsStealth ? "vehicle_b2_bomber" : Kind == Streak.Harrier ? _axis ? "vehicle_av8b_harrier_jet_opfor_mp" : "vehicle_av8b_harrier_jet_mp" : "vehicle_mig29_desert";
	string Voice => IsStealth ? "veh_b2" : "veh_mig29";
	Vector3 _from, _way;
	float _length;
	TimeSince _age;
	GameObject _attacker;
	int _life, _hits;
	bool _booms, _bursts, _closes;
	Vector3 _dropped;
	GameObject _bomb;
	SkinnedModelRenderer _body;
	SoundHandle _far, _near;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	float DropTime => (HalfWayOf( Kind ) + PastTarget) / Speed - BurstWait;

	/// <param name="attacker">Who called it, which only the host knows.</param>
	internal static void Fly( Scene scene, string kind, bool axis, Vector3 from, Vector3 to, float wait, GameObject attacker, int life )
	{
		var thing = scene.CreateObject( true );
		thing.Name = "Airstrike";
		thing.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var plane = thing.AddComponent<StrikePlane>();
		(plane.Kind, plane._axis) = (kind, axis);
		(plane._from, plane._way, plane._length, plane._age, plane._attacker, plane._life) = (from, (to - from).Normal, from.Distance( to ), -wait, attacker, life);
		thing.WorldTransform = new Transform( from, Rotation.LookAt( plane._way ) );
		SupportFire.On( thing, kind == Streak.Stealth ? "stealth_bomb_mp" : "artillery_mp", kind, life );
	}

	protected override void OnStart()
	{
		if ( !Application.IsDedicatedServer ) _ = Show();
	}

	async Task Show()
	{
		_body = await SupportCraft.ShowModel( GameObject, PlaneModel );
		if ( !this.IsValid() || IsStealth ) return;
		foreach ( var (bone, effect) in new[] { ("tag_engine_right", "fire/jet_afterburner"), ("tag_engine_left", "fire/jet_afterburner"), ("tag_right_wingtip", "smoke/jet_contrail"), ("tag_left_wingtip", "smoke/jet_contrail") } )
			EffectSystem.PlayOn( Scene, effect, () => !this.IsValid() ? null : _body.IsValid() && _body.TryGetBoneTransform( bone, out var place ) ? place.WithScale( 1 ) : WorldTransform );
	}

	protected override void OnUpdate()
	{
		if ( _age < 0 ) return;
		float gone = _age * Speed;
		if ( gone >= _length )
		{
			End();
			return;
		}
		WorldPosition = _from + _way * gone;
		Hear();
		if ( IsStealth )
		{
			DropAlong( gone - _length / 2 );
			return;
		}
		if ( _age >= DropTime && !_booms ) Drop();
		if ( _bomb.IsValid() )
		{
			float fell = _age - DropTime;
			_bomb.WorldPosition = _dropped + _way * BombSpeed * fell + Vector3.Down * BombFall * fell * fell / 2;
			if ( fell >= BurstWait ) _bomb.Destroy();
		}
		if ( _age >= DropTime + BurstWait && !_bursts )
		{
			_bursts = true;
			EffectSystem.Play( Scene, BurstEffect, new Transform( BurstAt, Rotation.LookAt( _way ) ) );
		}
		// They come down one after another, ahead of where it burst
		while ( _hits < Hits && _age >= DropTime + BurstWait + HurtWait + HurtTime * _hits / Hits ) Hit( _hits++ );
	}

	/// <summary>One bomb after another on both sides of the way.</summary>
	void DropAlong( float past )
	{
		if ( past > 0 && !_booms )
		{
			_booms = true;
			Mount?.Sounds?.PlayAt( "veh_b2_sonic_boom", WorldPosition );
		}
		while ( _hits < StealthHits && past >= MathX.Lerp( -StealthReach, StealthReach, _hits / (StealthHits - 1f) ) )
		{
			var luck = new Random( (int)_from.x ^ _hits++ * 7919 );
			var at = WorldPosition + Vector3.Cross( _way, Vector3.Up ) * ((float)luck.NextDouble() * 2 - 1) * Scatter;
			var hit = Scene.Trace.Ray( at, at + Vector3.Down * 10000 ).WithTag( "world" ).WithoutTags( "trigger", "playerclip" ).Run();
			if ( !hit.Hit ) continue;
			EffectSystem.Play( Scene, "explosions/stealth_bomb_mp", hit.HitPosition, Vector3.Up );
			Mount?.Sounds?.PlayAt( Mount.Sounds.FirstOf( "exp_airstrike_bomb", "artillery_impact" ), hit.HitPosition );
			Shake( Scene, hit.HitPosition, ShakeReach );
			if ( Networking.IsHost ) Blasts.Hurt( StealthRadius, StealthMost, StealthLeast, hit.HitPosition + Vector3.Up * 24, GameObject, _attacker, GameObject, float.MaxValue );
		}
	}

	Vector3 BurstAt => _dropped + _way * BombSpeed * BurstWait + Vector3.Down * BombFall * BurstWait * BurstWait / 2;

	void Drop()
	{
		_booms = true;
		_dropped = WorldPosition;
		Mount?.Sounds?.PlayAt( "veh_mig29_sonic_boom", WorldPosition );
		_bomb = new GameObject( true, "Bomb" ) { WorldTransform = WorldTransform };
		_bomb.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		if ( !Application.IsDedicatedServer ) _ = SupportCraft.ShowModel( _bomb, BombModel );
	}

	void Hit( int number )
	{
		// The same on every computer
		var luck = new Random( (int)_from.x ^ number * 7919 );
		var way = (Rotation.LookAt( _way ) * new Angles( MathX.Lerp( 55, 5, number / (float)Hits ), (float)luck.NextDouble() * 10 - 5, 0 ).ToRotation()).Forward;
		var hit = Scene.Trace.Ray( BurstAt, BurstAt + way * 10000 ).WithTag( "world" ).WithoutTags( "trigger", "playerclip" ).Run();
		if ( !hit.Hit ) return;
		var at = hit.HitPosition + hit.Normal * 4;
		if ( number % 3 == 0 )
		{
			Mount?.Sounds?.PlayAt( "artillery_impact", at );
			Shake( Scene, at, ShakeReach );
		}
		if ( Networking.IsHost ) Blasts.Hurt( Radius, MostDamage, LeastDamage, at, GameObject, _attacker, GameObject, float.MaxValue );
	}

	/// <summary>Let the ground tremble for whoever is close.</summary>
	internal static void Shake( Scene scene, Vector3 at, float reach )
	{
		if ( Application.IsDedicatedServer || !scene.Camera.IsValid() || Replay.Current is { IsOn: true } || 1 - scene.Camera.WorldPosition.Distance( at ) / reach is var share && share <= 0 ) return;
		scene.Camera.AddPunch( new Angles( Game.Random.Float( -1, 1 ), Game.Random.Float( -1, 1 ), Game.Random.Float( -1, 1 ) ) * 4 * share, 6, 0.7f );
	}

	void Hear()
	{
		if ( Mount?.Sounds is not { } sounds || !Scene.Camera.IsValid() ) return;
		_far ??= sounds.StartAt( $"{Voice}_dist_loop", WorldPosition );
		if ( !_closes && WorldPosition.Distance( Scene.Camera.WorldPosition ) < CloseBy )
		{
			_closes = true;
			_near = sounds.StartAt( $"{Voice}_close_loop", WorldPosition );
		}
		if ( _far.IsValid() ) _far.Position = WorldPosition;
		if ( _near.IsValid() ) _near.Position = WorldPosition;
	}

	void End()
	{
		// What it hit may still have to be told who did it
		if ( GameObject.IsValid() ) GameObject.Destroy();
	}

	protected override void OnDestroy()
	{
		_far?.Stop( 0.5f );
		_near?.Stop( 0.5f );
		if ( _bomb.IsValid() ) _bomb.Destroy();
	}
}
