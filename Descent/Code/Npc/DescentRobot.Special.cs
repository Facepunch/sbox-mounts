using System;

namespace Descent;

// descent_boss.lua and descent_spawn.lua
public sealed partial class DescentRobot
{
	[ConVar( "descent_skip_menu_spawn_animation", ConVarFlags.Saved | ConVarFlags.Replicated )]
	public static bool SkipMenuMorph { get; set; }
	static readonly int[] GateTypes = [0, 1, 8, 9, 10, 11, 12, 15, 16, 18, 19, 20, 22, 0, 8, 11, 19, 20, 8, 20, 8];
	bool _bossHit, _gated, _child, _deathSound, _finalBlast;
	float? _nextCloak, _teleport, _deathStart;
	[Sync] private float CloakEnd { get; set; }
	bool _wasCloaked;
	float _nextGate;

	void UpdateSpecial()
	{
		if ( !IsBoss )
		{
			SetCloak( Info.CloakType == 1 || (Info.CloakType == 2 && _animationReaction != "recoil") );
		}
		else
		{
			float now = Time.Now;
			_nextCloak ??= now + 10;
			if ( Cloaked )
			{
				if ( _bossHit ) { _bossHit = false; _teleport = (_teleport ?? now) - 2; }
				if ( now >= CloakEnd ) { SetCloak( false ); _nextCloak = now + 10; }
				else if ( CloakEnd - now > 7f / 3 && CloakEnd - now < 14f / 3 && now - (_teleport ?? 0) > 8 ) Teleport();
			}
			else if ( now >= _nextCloak || _bossHit )
			{
				_bossHit = false;
				CloakEnd = now + 7;
				SetCloak( true );
			}
			if ( Info.BossFlag == 2 ) Gate();
		}
		if ( Cloaked ) TintParts();
	}

	void TintParts()
	{
		if ( _parts is null ) return;
		Color tint = Color.White;
		Material material = null;
		if ( Cloaked && Health > 0 && (!IsBoss || Time.Now < CloakEnd) )
		{
			float transition = IsBoss ? MathF.Min( CloakEnd - Time.Now, Time.Now - CloakEnd + 7 ) : 1;
			if ( transition >= 0.5f ) material = GameMount.Current?.CloakMaterial;
			float level = transition < 1 ? MathF.Floor( (transition - 0.5f) * 28 ) : DescentCloak.Pulse( Time.Now );
			tint = transition < 0.5f ? (Color.White * Math.Clamp( 0.5f - transition, 0, 1 )).WithAlpha( 1 ) : Color.Black.WithAlpha( 1 - level / 33 );
		}
		foreach ( var part in _parts ) if ( part.IsValid() ) DescentCloak.Shade( part, tint, material );
	}

	void Teleport()
	{
		if ( !Enemy.IsValid() ) return;
		Vector3? point = Visibility_ > 0 ? AimCenter( Enemy ) :
			_lastSeenEnemy == Enemy && Time.Now - _lastVisibleTime < 8 ? _lastSeenPosition : null;
		if ( point is not { } target ) return;
		var origin = WorldPosition;
		Vector3? best = null;
		float high = float.NegativeInfinity;
		for ( int i = 0; i < 36; i++ )
		{
			var offset = Vector3.Random.Normal * Game.Random.Float( 350, 950 );
			var pos = origin + offset;
			float distance = pos.Distance( target );
			if ( distance is < 350 or > 1800 || MovementHull( origin, pos ) is { Hit: true } or { StartedSolid: true } ) continue;
			var box = GetCollisionBounds( Rotation.LookAt( target - pos ) );
			if ( HullTrace( pos, pos, box ).Run() is { Hit: true } or { StartedSolid: true } ) continue;
			var sight = Scene.Trace.Ray( pos + Center - origin, target ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( Body( Enemy ) ).Run();
			float score = (sight.Hit ? 0 : 10000) + (Health / StartHealth < 0.35f ? distance : -MathF.Abs( distance - 900 )) + offset.Length * 0.1f;
			if ( score > high ) { high = score; best = pos; }
		}
		if ( best is not { } dest ) return;
		WorldPosition = dest;
		UpdateMineSegment();
		Velocity = Vector3.Zero;
		_teleport = Time.Now;
		AmbientRevision++;
		DescentEffects.PlayGameSound( GameMount.Current.Pig.ClipSound( 10 ), dest );
		SetCollisionAngles( Rotation.LookAt( target - dest ) );
	}

	void Gate()
	{
		if ( !ValidTarget( Enemy ) || Time.Now < _nextGate ) return;
		if ( Connection.All.Count <= 1 && QuickMagnitude( Body( Enemy ).WorldPosition - WorldPosition ) / 4 >= 1500
			&& (Visibility_ == 0 || DescentCloak.IsCloaked( Enemy ) || Enemy.GetComponent<DescentRobot>()?.Cloaked == true) ) return;
		float interval = 5 - Difficulty * 0.5f;
		_nextGate = Time.Now + interval / 4;
		int count = 0;
		foreach ( var robot in Scene.GetAllComponents<DescentRobot>() )
			if ( robot._gated && !robot.Dead && robot.Health > 0 ) count++;
		if ( count > 2 * Difficulty + 3 ) return;
		if ( SpawnChild( Scene, CaptureRelease( 2, GateTypes[Game.Random.Int( 0, GateTypes.Length - 1 )], 1 ), this, true ) ) _nextGate = Time.Now + interval;
	}

	bool _contained;

	static bool ActivateChild( DescentRobot child, DescentLevel mine, int segment )
	{
		var obj = child.GameObject;
		if ( mine.IsValid() )
		{
			child._mine = mine;
			child._segment = mine.FindSegment( child.WorldPosition, segment );
			child._behavior = child._runFrom ? RunFrom : Normal;
		}
		if ( !Networking.IsActive ) obj.Enabled = true;
		else if ( !obj.NetworkSpawn( new NetworkSpawnOptions { StartEnabled = true, OwnerTransfer = OwnerTransfer.Fixed } ) )
		{
			obj.Destroy();
			return false;
		}
		if ( mine.IsValid() )
		{
			if ( child._gated ) mine.RobotGated( child );
			else mine.RegisterRobotChild( obj );
		}
		return true;
	}

	// Only retain the Lua timer inputs until the next simulation tick.
	internal readonly record struct Release( float At, int Kind, int Id, int Count, Vector3 Origin,
		Vector3 Speed, GameObject Parent, GameObject Target, DescentShot.Lifetime Life, int Segment )
	{
		internal void Spawn( Scene scene )
		{
			if ( Life.Expired || (Kind == 7 && !DescentDrop.Drops) ) return;
			for ( int i = 0; i < Count; i++ )
			{
				if ( Kind == 7 ) DescentDrop.Spawn( Id, Origin, Speed );
				else SpawnChild( scene, this, null, false );
			}
		}
	}

	Release CaptureRelease( int kind, int id, int count ) => new( Time.Now, kind, id, count, WorldPosition,
		Velocity, GameObject, Enemy, new( _mine, _mine.IsValid() ? _mine.ShotGeneration : Guid.Empty ), _segment );

	static bool SpawnChild( Scene scene, Release spawn, DescentRobot source, bool gate )
	{
		var prefab = PrefabFile.Load( $"mount://descent/npc/robot_{spawn.Id:00}.prefab" );
		if ( prefab is null ) return false;
		var obj = GameObject.Clone( prefab, new CloneConfig
		{
			StartEnabled = false,
			Transform = new Transform( spawn.Origin, Rotation.Identity )
		} );
		var child = obj.GetComponent<DescentRobot>( true );
		child._child = true;
		child._gated = gate;
		child._runFrom = gate && spawn.Id == 10;
		if ( !gate && source is not null )
		{
			// FIREBALL.C object_create_egg creates every explicitly contained
			// robot at the parent's position. No VJ random-spawn placement roll.
			var direction = QuickNormal( spawn.Speed ) + source.MineScatter();
			child.Velocity = QuickNormal( direction ) * ((32 * MovementScale + QuickMagnitude( spawn.Speed )) * 2);
			child._aiState = child._aiGoal = 3;
			child.RaiseAwareness( 4 );
			child._contained = true;
			return ActivateChild( child, spawn.Life.Level, spawn.Segment );
		}
		child.CollisionBoundsFromModel();
		var scatter = (spawn.Speed.Normal + new Vector3( Game.Random.Float( -0.5f, 0.5f ), Game.Random.Float( -0.5f, 0.5f ), Game.Random.Float( -0.5f, 0.5f ) )).Normal;
		float distance = child.Hull.Size.Length / 2 + (gate ? source.Hull.Size.Length : child.Hull.Size.Length) / 2;
		for ( int i = 0; i < 8; i++ )
		{
			var dest = spawn.Origin + (i == 0 && !gate ? scatter : Vector3.Random.Normal) * distance;
			var sweep = scene.Trace.Box( child.Hull, spawn.Origin, dest ).IgnoreGameObjectHierarchy( obj ).WithoutTriggers();
			if ( spawn.Parent.IsValid() ) sweep = sweep.IgnoreGameObjectHierarchy( spawn.Parent );
			var trace = sweep.Run();
			if ( trace.Hit || trace.StartedSolid ) continue;
			if ( gate && scene.Trace.Box( child.Hull, dest, dest ).IgnoreGameObjectHierarchy( obj ).WithoutTriggers().Run().StartedSolid ) continue;
			obj.WorldPosition = dest;
			if ( !gate ) child.Velocity = scatter * ((320 + spawn.Speed.Length) * 2);
			if ( spawn.Target.IsValid() )
			{
				child.Enemy = child._lastSeenEnemy = spawn.Target;
				child._lastSeenPosition = spawn.Target.WorldPosition;
				child._lastVisibleTime = Time.Now;
			}
			return ActivateChild( child, spawn.Life.Level, spawn.Segment );
		}
		obj.Destroy();
		return false;
	}

	protected override bool BeginDeathSequence( IDamageable.DeathEvent death )
	{
		if ( !Dead && _mine.IsValid() && !IsProxy ) _mine.RobotKilled( this, death.DamageInfo.Attacker );
		Dead = true;
		ReleaseRelationships();
		EndGeometry();
		AmbientRevision = 0;
		StopAmbient();
		MorphStart = 0;
		_morphEnd = null;
		SetCloak( false );
		_deathStart = Time.Now;
		return true;
	}

	void UpdateDeath( float elapsed )
	{
		// VJ creature base calls CustomOnKilled only after DeathDelayTime.
		if ( !IsBoss )
		{
			if ( elapsed >= 0.25f ) { _deathStart = null; FinishDeath(); }
			return;
		}
		if ( elapsed >= 6 )
		{
			if ( !_finalBlast )
			{
				_finalBlast = true;
				if ( _placement.IsValid() ) _placement.BossDestroyed();
				DescentEffects.PlayGameSound( 11, WorldPosition );
			}
			if ( elapsed >= 6.25f ) { _deathStart = null; FinishDeath(); }
			return;
		}
		float dt = Math.Clamp( Time.Delta, 0, 0.2f );
		var a = WorldRotation.Angles();
		SetCollisionAngles( Rotation.From( a + new Angles( elapsed / 9, elapsed / 5, elapsed / 7 ) * (360 * dt) ) );
		bool late = elapsed > 6 - 0x2ae14 / 65536f;
		if ( late && !_deathSound ) { _deathSound = true; DescentEffects.PlayGameSound( 185, WorldPosition ); return; }
		if ( Game.Random.Int( 0, 32767 ) >= dt * 65536 * (late ? 16 : 8) ) return;
		var pos = WorldPosition + Vector3.Random.Normal * (VisualRadius / 2);
		if ( Scene.Trace.Ray( pos, pos ).IgnoreGameObjectHierarchy( GameObject ).Run().StartedSolid ) return;
		float size = ((late ? 1 : 0.5f) + Game.Random.Int( 0, 32767 ) / 65536f) * 8;
		DescentEffects.PlayClip( 2, pos, size * (1 + Game.Random.Int( 0, 32767 ) / 16384f) * 10, 0, this );
	}

	protected override GameObject CreateRagdoll() => null;
	protected override void OnDeath( IDamageable.DeathEvent death )
	{
		Dead = true;
		if ( !IsProxy && GameMount.Current is not null )
		{
			var info = Info;
			DropContents();
			DescentEffects.PlayClip( info.Explosion2VClip < 0 ? 2 : info.Explosion2VClip, WorldPosition, VisualRadius * 2.5f, 0.02f );
			DescentEffects.PlayGameSound( info.Explosion2Sound, WorldPosition );
			BreakUp();
		}
		base.OnDeath( death );
	}
}
