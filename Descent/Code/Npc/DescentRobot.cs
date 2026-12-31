using System;
using System.Collections.Generic;
using Sandbox.Npcs;

namespace Descent;

[Hide]
public sealed partial class RobotSceneState : Component
{
	internal int Credits;

	// GMod assigns entity slots globally. Sandbox has GUIDs, so use the
	// scene's actor registration order and recycle the lowest vacated slot.
	readonly Dictionary<GameObject, int> _actorSlots = new();
	readonly List<GameObject> _actors = new();
	float _lastRoster = float.NegativeInfinity;

	// Each robot keeps the exact ordered snapshot from its own last
	// relationship scan. Never share hostility, health or sight decisions.
	// VJ hooks.lua excludes same-class NPCs from RelationshipEnts. Keep the
	// class in the ordered snapshot so different observers can share one array.
	(GameObject Actor, int RobotType)[] _candidates = [];
	readonly List<(GameObject Actor, int RobotType)> _scan = [];

	internal (GameObject Actor, int RobotType)[] ScanCandidates( DescentRobot observer )
	{
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
		{
			if ( npc.GameObject.GetComponent<PlayerController>() != null ) continue;
			_scan.Add( (npc.GameObject, npc is DescentRobot robot ? robot.RobotIndex : -1) );
			if ( npc is not DescentRobot ) observer.MaintainRelationship( npc );
		}
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			_scan.Add( (player.GameObject, -1) );
		bool same = _scan.Count == _candidates.Length;
		for ( int i = 0; same && i < _scan.Count; i++ )
			same = _scan[i] == _candidates[i];
		if ( !same ) _candidates = _scan.ToArray();
		_scan.Clear();
		return _candidates;
	}

	internal void IndexActors()
	{
		if ( _lastRoster == Time.Now ) return;
		_lastRoster = Time.Now;
		for ( int i = 0; i < _actors.Count; i++ )
		{
			var old = _actors[i];
			if ( old is null || old.IsValid() ) continue;
			_actorSlots.Remove( old );
			_actors[i] = null;
		}
		int free = 0;
		foreach ( var receiver in Scene.GetAllComponents<IDamageable>() )
		{
			if ( receiver is not Component component || !component.IsValid() ) continue;
			var actor = component.GameObject;
			if ( component is not BaseNpc && actor.GetComponent<PlayerController>() is null ) continue;
			if ( _actorSlots.ContainsKey( actor ) ) continue;
			while ( free < _actors.Count && _actors[free] is not null ) free++;
			_actorSlots.Add( actor, free + 1 );
			if ( free == _actors.Count ) _actors.Add( actor );
			else _actors[free] = actor;
		}
	}

	internal int ActorIndex( GameObject actor )
	{
		if ( _actorSlots.TryGetValue( actor, out int index ) ) return index;
		_lastRoster = float.NegativeInfinity;
		IndexActors();
		return _actorSlots.TryGetValue( actor, out index ) ? index : int.MaxValue;
	}
	internal float ScanTime, Agitation;

	// descent_player_gunfire.lua. Multiple listeners can observe the same native
	// stimulus. Retain only its deadline and source id, never a pawn or a scene.
	internal readonly Queue<DescentShot.SmartSplit> Splits = new();
	Queue<DescentRobot.Release> _releases;
	internal void QueueRelease( DescentRobot.Release release ) => (_releases ??= new()).Enqueue( release );
	readonly Dictionary<Guid, (float Next, float Expiry)> _reports = new();
	protected override void OnFixedUpdate()
	{
		SampleProjectiles();
		while ( Splits.TryPeek( out var pending ) && pending.At < Time.Now )
		{
			Splits.Dequeue();
			if ( GameMount.Current?.Pig is not null ) pending.Spawn();
		}
		while ( _releases is not null && _releases.TryPeek( out var release ) && release.At < Time.Now )
		{
			_releases.Dequeue();
			if ( GameMount.Current?.Pig is not null ) release.Spawn( Scene );
		}
		if ( _reports.Count == 0 ) return;
		foreach ( var pair in _reports )
			if ( Time.Now >= MathF.Max( pair.Value.Next, pair.Value.Expiry ) ) _reports.Remove( pair.Key );
	}

	internal void Gunfire( GameObject source, Vector3 position, float expiry = 0 )
	{
		if ( !source.IsValid() || source.Tags.Has( "notarget" ) || source.GetComponent<DescentRobot>() is not null ) return;
		if ( expiry != 0 && expiry <= Time.Now ) return;
		_reports.TryGetValue( source.Id, out var last );
		if ( expiry != 0 && expiry <= last.Expiry ) return;
		bool suppressed = Time.Now < last.Next;
		_reports[source.Id] = (suppressed ? last.Next : Time.Now + 0.2f, MathF.Max( last.Expiry, expiry ));
		if ( suppressed ) return;
		foreach ( var robot in Scene.GetAllComponents<DescentRobot>() )
		{
			if ( robot.Dead || robot.Health <= 0 || robot.IsProxy || !robot.ValidTarget( source ) ) continue;
			if ( (robot.WorldPosition - position).LengthSquared <= 800 * 800 ) robot.HearGunfire( source, position );
		}
	}
}

/// <summary>
/// Flyer logic follows the tuned addon. Shared records belong to the active retail mount.</summary>
public sealed partial class DescentRobot : BaseNpc, Component.IHasBounds
{
	/// <summary>ENT.DescentUnitScale / ENT.DescentMovementScale (flyer_base/shared.lua): 10 source units per Descent unit.</summary>
	internal const float UnitScale = 10f, MovementScale = 10f;

	[ConVar( "descent_difficulty", ConVarFlags.Saved | ConVarFlags.Replicated, Help = "Descent difficulty: 0 Trainee, 1 Rookie, 2 Hotshot, 3 Ace, 4 Insane" )]
	public static int GlobalDifficulty { get; set; } = 2;

	[ConVar( "descent_hunt_memory", ConVarFlags.Saved | ConVarFlags.Replicated, Help = "Seconds robots investigate intruders after sight, gunfire or a hit" )]
	public static float HuntMemory { get => _huntMemory; set => _huntMemory = Math.Clamp( value, 8, 180 ); }
	static float _huntMemory = 45f;

	[ConVar( "descent_gopher_always_mines", ConVarFlags.Saved | ConVarFlags.Replicated, Help = "Moving Gophers drop mines even without a visible enemy" )]
	public static bool GopherAlwaysMines { get; set; }

	/// <summary>Which robot_info record this NPC is (ENT.DescentRobotIndex).</summary>
	[Property] public int RobotIndex { get; set; }

	// EntitySpawner previews the cached prefab upright and lifts its origin by
	// -bounds.Mins.z. Supply the Lua menu clearance only on that prefab root.
	// Live bounds, child spawns and authored level placements stay model-sized.
	BBox Component.IHasBounds.LocalBounds
	{
		get
		{
			if ( GameObject != Scene || GameMount.Current?.Pig == null ) return new BBox( Vector3.Zero, Vector3.Zero );
			var hull = PolyModelLoader.Bounds( PolyModel );
			float offset = RobotIndex is 17 or 23 ? 152 : 98;
			// GMod TryFixPropPosition pushes an embedded hull out after spawn.
			// Round outward because a flush box can start solid in Sandbox.
			return new BBox( hull.Mins.WithZ( MathF.Min( -offset, MathF.Floor( hull.Mins.z ) ) ), hull.Maxs );
		}
	}

	/// <summary>VJ_NPC_Class = CLASS_HACKED_MINING_BOTS.</summary>
	public override string Faction => Factions.Robots;

	internal static class Factions
	{
		public const string Robots = "descent_robots";
	}

	RobotSceneState Shared => Scene.GetOrAddComponent<RobotSceneState>();
	/// <summary>Stable per-robot integer, standing in for ent:EntIndex() in the addon's per-robot variation.</summary>
	internal int EntIndex { get; private set; }

	internal RobotInfo Info => GameMount.Current.Pig.Robots[RobotIndex];
	internal PigFile.PolyModel PolyModel => GameMount.Current.Pig.Models[Info.ModelNumber];

	// ENT.DescentDifficulty: 0..4, from the descent_difficulty convar at spawn.
	internal int Difficulty { get; private set; } = 2;
	internal float StartHealth { get; private set; }
	internal bool Dead { get; private set; }

	protected override void SetupRelationships()
	{
		// VJ class CLASS_HACKED_MINING_BOTS with Behavior = AGGRESSIVE: friendly to its own class, hostile to
		// every other live actor (players and NPCs alike). The addon's CheckRelationship == D_LI / D_HT.
		SetRelationship( Factions.Robots, Disposition.Friendly );
		SetRelationship( Sandbox.Npcs.Factions.Player, Disposition.Hostile );
		SetRelationship( Sandbox.Npcs.Factions.Ally, Disposition.Hostile );
		SetRelationship( Sandbox.Npcs.Factions.Citizen, Disposition.Hostile );
		SetRelationship( Sandbox.Npcs.Factions.Enemy, Disposition.Hostile );
		SetRelationship( Sandbox.Npcs.Factions.Monster, Disposition.Hostile );
	}

	protected override void OnStart()
	{
		base.OnStart();
		if ( IsProxy )
		{
			// The editor can stream a second gameplay assembly to a guest with
			// the mount installed. Bind replicated models without replacing HP,
			// allocating an AI slot or dereferencing that assembly's static PIG.
			IsBoss = RobotIndex is 17 or 23;
			BindParts( RemotePartCount() );
			UpdateRemoteMorph();
			return;
		}
		if ( GameMount.Current?.Pig == null )
		{
			Log.Warning( "Descent robot requires the mounted retail PIG and HOG." );
			return;
		}
		EntIndex = Shared.ActorIndex( GameObject );
		GameObject.Tags.Add( "descent_robot" );
		var stats = Info;

		// Init(): ApplyDifficulty( descent_difficulty, initialize )
		ApplyDifficulty( GlobalDifficulty, true );
		if ( stats.BossFlag > 0 ) IsBoss = true;
		DescentSourceContactBody = stats.AttackType == 1;
		CollisionBoundsFromModel();
		InitMineRobot();
		InitializeModel();
	}

	internal bool IsBoss { get; private set; }
	internal bool DescentSourceContactBody { get; private set; }

	/// <summary>Descent_ApplyDifficulty (shared.lua).</summary>
	internal void ApplyDifficulty( int difficulty, bool initialize )
	{
		Difficulty = Math.Clamp( difficulty, 0, 4 );
		float health = MathF.Max( Info.Strength, 1 );
		float fraction = initialize ? 1 : Math.Clamp( Health / MathF.Max( StartHealth, 1 ), 0, 1 );
		if ( initialize || StartHealth != health )
			Health = initialize ? health : MathF.Max( MathF.Ceiling( health * fraction ), 1 );
		StartHealth = health;
		MaxHealth = health;
	}

	// ----- Flight profile (descent_ai.lua Descent_GetFlightProfile) -----

	internal readonly record struct FlightProfile( float maxSpeed, float circleDistance, float turnTime, float fieldOfView,
		float evadeSpeed, float firingWait, float drag, float mass, int attackType );


	internal FlightProfile Profile
	{
		get
		{
			var s = Info;
			int d = Math.Clamp( Difficulty, 0, 4 );
			return new FlightProfile(
				s.MaxSpeed[d], s.CircleDistance[d], s.TurnTime[d], s.FieldOfView[d], s.EvadeSpeed[d], s.FiringWait[d],
				s.Drag, MathF.Max( s.Mass, 0.01f ), s.AttackType );
		}
	}

	// ----- Geometry helpers -----

	/// <summary>Descent_GetVisualRadius: model radius (Descent units) * 10 * model scale.</summary>
	internal float VisualRadius => PolyModel.Radius * UnitScale * GameObject.WorldScale.x;

	/// <summary>ent:WorldSpaceCenter() — the centre of the collision bounds in world space.</summary>
	internal Vector3 Center => WorldPosition + Hull.Center;

	/// <summary>Descent_QuickMagnitude: Descent's approximate vector length (fix_vector_mag / vm_vec_mag_quick).</summary>
	internal static float QuickMagnitude( Vector3 v )
	{
		float a = MathF.Abs( v.x ), b = MathF.Abs( v.y ), c = MathF.Abs( v.z );
		if ( a < b ) (a, b) = (b, a);
		if ( b < c ) (b, c) = (c, b);
		if ( a < b ) (a, b) = (b, a);
		return a + b * 3 / 8 + c * 3 / 16;
	}

	internal static Vector3 QuickDirection( Vector3 v )
	{
		float length = QuickMagnitude( v );
		return length > 0 ? v / length : new Vector3( 1, 0, 0 );
	}

	/// <summary>(1 - drag)^whole * (1 - frac * drag): Descent's per-64Hz-step drag, used by flight, impact and turning.</summary>
	internal static float Damping( float drag, float dt )
	{
		float steps = dt * 64;
		float whole = MathF.Floor( steps );
		return MathF.Pow( 1 - drag, whole ) * (1 - (steps - whole) * drag);
	}

	internal Vector3 Forward => WorldRotation.Forward;
	internal Vector3 Right => WorldRotation.Right;
	internal Vector3 Up => WorldRotation.Up;
}
