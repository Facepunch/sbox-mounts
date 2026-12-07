namespace GoldSrc.HalfLife;

[Title( "Osprey" ), Category( "Half-Life" )]
[Alias( "GoldSrc.HalfLifeOsprey" )]
[NpcDefinition( "monster_osprey", "osprey", MonsterClass.Machine, 400, 62, 64, 170, Movement = NpcMovement.Flying, IdleSequence = "rotor" )]
public sealed class Osprey : Aircraft
{
	internal override float ViewDot => 0;

	internal override float SpeedPerPitchStep => 75;
	internal override float RotorAttenuation => 0.15f;
	internal override string RotorSample => "apache/ap_rotor4.wav";
	internal override string DebrisModel => "osprey_bodygibs";

	readonly List<HumanGrunt> _units = [];
	TimeUntil _nextDeployment;
	bool _ready;
	float _leftEngine = 200, _rightEngine = 200;

	internal override void PlaceAtSpawn()
	{
		_nextDeployment = 1;
		_ready = true;
		if ( GetComponent<AircraftMapActor>().IsValid() ) return;
		var floor = Scene.Trace.Ray( WorldPosition + Vector3.Up * 8, WorldPosition + Vector3.Down * 160 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "npc", "player", "trigger" ).Run();
		if ( floor.Hit )
		{
			var ceiling = Scene.Trace.Ray( floor.EndPosition + Vector3.Up * 8, floor.EndPosition + Vector3.Up * 512 )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "npc", "player", "trigger" ).Run();
			WorldPosition = ceiling.EndPosition - Vector3.Up * 64;
		}
	}

	protected override void Think()
	{
		if ( WaitingForTrigger || !_ready || _nextDeployment > 0 ) return;
		var actor = GetComponent<AircraftMapActor>();
		if ( _units.Count == 0 )
		{
			_units.AddRange( Scene.GetAllComponents<HumanGrunt>().Where( grunt => grunt.Health > 0 ).Take( 24 ) );
			if ( _units.Count == 0 )
			{
				if ( actor.IsValid() ) { GameObject.Destroy(); return; }
				_units.AddRange( new HumanGrunt[4] );
			}
			if ( actor.IsValid() && actor.Map.IsValid() )
				FlyTo( actor.Map.Find( actor.Target ) as Maps.PathNode, Vector3.Zero );
		}

		if ( actor.IsValid() )
		{
			if ( !_goal.IsValid() ) return;
			if ( _hovering )
			{
				if ( _units.Any( unit => unit.IsValid() && unit.RopeAnchor.HasValue ) ) return;
				_hovering = false;
				_elapsed = 0;
			}
			if ( !AdvanceFlight() ) return;
		}
		else
		{
			_nextDeployment = 1;
			if ( _units.Any( unit => unit.IsValid() && unit.RopeAnchor.HasValue ) ) return;
		}

		var gruntPrefab = Sandbox.Mounting.MountUtility.TryParse( ModelPath, out var mount ) ?
			$"mount://{mount}/entities/npcs/monster_human_grunt.prefab" : HumanGrunt.DeploymentPrefab;
		var slot = 0;
		for ( int exit = 0; exit < 4; ++exit )
		{
			while ( slot < _units.Count && _units[slot].IsValid() && _units[slot].Health > 0 ) slot++;
			if ( slot == _units.Count ) break;
			var forward = exit % 2 == 0 ? 32 : -64;
			var right = exit < 2 ? 100 : -100;
			var start = WorldTransform.PointToWorld( new Vector3( forward, -right, -96 ) );
			var ground = Scene.Trace.Ray( start, start + Vector3.Down * 4096 )
				.IgnoreGameObjectHierarchy( GameObject ).Run();
			if ( !ground.Hit || ground.GameObject?.GetComponentInParent<IDamageable>() is not null ) continue;
			_units[slot] = HumanGrunt.Deploy( this, start, WorldRotation, gruntPrefab );
		}
	}

	Maps.PathNode _goal;
	Vector3 _from, _fromVelocity, _endVelocity;
	Rotation _fromRotation;
	float _duration;
	TimeSince _elapsed;
	bool _hovering;

	void FlyTo( Maps.PathNode next, Vector3 velocity )
	{
		_goal = next;
		if ( !_goal.IsValid() ) return;
		_from = WorldPosition;
		_fromRotation = WorldRotation;
		_fromVelocity = velocity;
		_endVelocity = Rotation.FromYaw( next.WorldRotation.Yaw() ).Forward * next.Speed;
		_duration = 2 * _from.Distance( next.WorldPosition ) / System.MathF.Max( 1, velocity.Length + next.Speed );
		_elapsed = 0;
	}

	bool AdvanceFlight()
	{
		float elapsed = System.MathF.Min( _elapsed, _duration );
		float t = _duration > 0 ? elapsed / _duration : 1;
		float blend = t * t * (3 - 2 * t);
		WorldPosition = Vector3.Lerp( _from + _fromVelocity * elapsed,
			_goal.WorldPosition - _endVelocity * (_duration - elapsed), blend );
		WorldRotation = Rotation.Slerp( _fromRotation, _goal.WorldRotation, blend );
		if ( t < 1 ) return false;

		var deploy = _goal.Speed == 0;
		var next = _goal.Next;
		if ( _units.All( unit => unit.IsValid() && unit.Health > 0 ) )
		{
			// Skip resupply stops while the ground squad is intact.
			var remaining = _goal.Map.Entities.Count;
			while ( next.IsValid() && next.Speed < 400 && remaining-- > 0 ) next = next.Next;
		}
		FlyTo( next, _endVelocity );
		_hovering = deploy;
		return deploy;
	}

	internal override void ModifyDamage( Component.IDamageable.DamageEvent damage )
	{
		if ( !HitStudioModel( damage.DamageInfo ) ) return;
		var groups = HitGroups( damage.DamageInfo );
		if ( groups.Has( "hitgroup_2" ) )
		{
			if ( _leftEngine < 0 ) damage.Cancelled = true;
			else _leftEngine -= damage.AcceptedDamage;
		}
		else if ( groups.Has( "hitgroup_3" ) )
		{
			if ( _rightEngine < 0 ) damage.Cancelled = true;
			else _rightEngine -= damage.AcceptedDamage;
		}
		else if ( !groups.Has( "hitgroup_1" ) && damage.AcceptedDamage <= 50 ) damage.Cancelled = true;
	}

}
