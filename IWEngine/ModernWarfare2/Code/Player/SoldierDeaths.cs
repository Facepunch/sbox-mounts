using ModernWarfareTwo.Formats;
using Sandbox.Animation;

namespace ModernWarfareTwo;

/// <summary>The ways to die, and which of them goes with what a soldier did. The names are from the game's own script for that, mp/playeranim.script.</summary>
sealed class SoldierDeaths( SoldierRig rig, ZoneAnimation[] clips )
{
	const string GraphPath = "animations/soldiers/death";

	/// <summary>Where an explosion or a load of shot came from decides how they fall.</summary>
	public enum Cause { Bullet, Explosion, Shotgun }

	static string[] NamesFor( Pose pose, Cause cause, int way ) => cause switch
	{
		Cause.Explosion when pose is Pose.Run or Pose.Sprint => way switch { 0 => ["pb_explosion_rundeath_f1", "pb_explosion_rundeath_f2", "pb_explosion_rundeath_f3"], 1 => ["pb_explosion_rundeath_b1", "pb_explosion_rundeath_b2"], 2 => ["pb_explosion_rundeath_l1"], _ => ["pb_explosion_rundeath_r1"] },
		Cause.Explosion when pose is not (>= Pose.Prone and <= Pose.CrawlRight) => way switch { 0 => ["pb_explosion_death_f1"], 1 => ["pb_explosion_death_b1", "pb_explosion_death_b2", "pb_explosion_death_b3"], 2 => ["pb_explosion_death_l1", "pb_explosion_death_l2"], _ => ["pb_explosion_death_r1"] },
		Cause.Shotgun when pose is Pose.Stand or Pose.StandAim => way switch { 0 => ["pb_shotgun_death_front"], 1 => ["pb_shotgun_death_back1", "pb_shotgun_death_back2"], 2 => ["pb_shotgun_death_spinl"], _ => ["pb_shotgun_death_spinr"] },
		_ => NamesFor( pose )
	};

	static string[] NamesFor( Pose pose ) => pose switch
	{
		>= Pose.Down => ["pb_laststand_death"],
		Pose.Prone or Pose.Crawl or Pose.CrawlBack or Pose.CrawlLeft or Pose.CrawlRight => ["pb_prone_death_quickdeath"],
		Pose.Crouch or Pose.CrouchAim => ["pb_crouch_death_headshot_front", "pb_crouch_death_clutchchest", "pb_crouch_death_flip", "pb_crouch_death_fetal", "pb_crouch_death_falltohands"],
		Pose.RunBack => ["pb_death_run_back"],
		Pose.RunLeft or Pose.CrouchRunLeft => ["pb_death_run_left"],
		Pose.RunRight or Pose.CrouchRunRight => ["pb_death_run_right"],
		Pose.CrouchRun => ["pb_crouchrun_death_drop", "pb_crouchrun_death_crumple"],
		Pose.Run or Pose.Sprint => ["pb_death_run_forward_crumple", "pb_death_run_onfront", "pb_death_run_stumble"],
		_ => ["pb_stand_death_neckdeath", "pb_stand_death_headchest_topple", "pb_stand_death_frontspin", "pb_stand_death_nervedeath", "pb_stand_death_legs", "pb_stand_death_lowerback", "pb_stand_death_head_collapse", "pb_stand_death_neckdeath_thrash", "pb_stand_death_chest_blowback", "pb_stand_death_chest_spin", "pb_stand_death_shoulder_stumble", "pb_stand_death_head_straight_back", "pb_stand_death_tumbleback", "pb_stand_death_kickup", "pb_stand_death_stumbleforward", "pb_stand_death_leg", "pb_stand_death_leg_kickup", "pb_stand_death_headshot_slowfall", "pb_stand_death_shoulderback"]
	};

	public static SoldierDeaths Register( MountContext context, SoldierRig rig )
	{
		var clips = Enum.GetValues<Pose>().SelectMany( x => Enum.GetValues<Cause>().SelectMany( y => Enumerable.Range( 0, 4 ).SelectMany( z => NamesFor( x, y, z ) ) ) ).Distinct().Select( rig.Get ).Where( x => x is not null ).ToArray();
		if ( clips.Length == 0 ) return null;
		rig.Register( context, clips.Select( x => x.Name ), SoldierClips.ArmsBone );
		context.Add( ResourceType.AnimationGraph, GraphPath, new ClipGraph( rig.SkeletonPath, clips.Select( x => (x.Name, rig.ClipPath( x.Name )) ).ToArray(), _ => 0, () => rig.Prepare( clips ) ) );
		return new( rig, clips );
	}

	public SoldierRig Rig => rig;
	Graph _graph;
	/// <summary>Null until <see cref="PrepareAsync"/> is done.</summary>
	public Graph Graph => _graph;

	/// <summary>Get it ready while they live, as there is no time for that when they die.</summary>
	public async Task PrepareAsync() => _graph ??= await ClipGraph.LoadPreparedAsync( $"mount://{GameMount.Id}/{GraphPath}.ag" );

	public ZoneAnimation Get( string name ) => clips.FirstOrDefault( x => x.Name == name );

	/// <summary>One of those for what a soldier did last, or null.</summary>
	/// <param name="way">Where it came from: in front, behind, left or right.</param>
	public ZoneAnimation Pick( Pose pose, Cause cause = Cause.Bullet, int way = 0 ) => clips.Where( x => NamesFor( pose, cause, way ).Contains( x.Name ) ).ToArray() is { Length: > 0 } own ? Game.Random.FromArray( own ) : null;
}

/// <summary>A dead soldier, who falls like in the game and stays the way he ends up.</summary>
[Hide]
public sealed class FallenSoldier : Component
{
	const float Gravity = 800, StepUp = 24, Slope = 40;
	/// <summary>The oldest makes room for a new one.</summary>
	const int MostBodies = 20;
	RealTimeSince _age = 0;
	bool _over;

	/// <summary>Whether soldiers die with the game's own animations.</summary>
	[ConVar( "mw2.death_animations", ConVarFlags.Saved, Help = "Soldiers die with the game's own animations instead of as ragdolls" )]
	public static bool IsWanted { get; set; } = true;

	SkinnedModelRenderer _body;
	ZoneAnimation _clip;
	Vector3 _way;
	Rotation _facing;
	float _time, _falls;
	bool _blocked;
	int _notes;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	/// <summary>Let the body that the engine left behind fall like the game's do, instead of as a ragdoll.</summary>
	/// <param name="at">Where his feet were.</param>
	/// <returns>The name of the animation, or null when there is none.</returns>
	internal static string Begin( GameObject corpse, SoldierFigure figure, Vector3 at, float yaw )
	{
		if ( !IsWanted || figure is null || !corpse.IsValid() || corpse.GetComponentInChildren<SkinnedModelRenderer>() is not { } body || Mount?.Deaths is not { Graph: { } graph } deaths || deaths.Pick( figure.Pose ) is not { } clip ) return null;
		if ( corpse.GetComponentInChildren<ModelPhysics>( true ) is { } physics )
		{
			physics.Enabled = false;
			physics.Destroy();
		}
		// What is left of it are the limbs
		foreach ( var limb in corpse.GetComponentsInChildren<Rigidbody>( true ).Select( x => x.GameObject ).Where( x => x != corpse && x != body.GameObject && !x.IsAncestor( body.GameObject ) ).Distinct().ToArray() ) limb.Destroy();
		// Nothing can hit or bump into him any more
		foreach ( var shape in corpse.GetComponentsInChildren<ModelHitboxes>( true ).Cast<Component>().Concat( corpse.GetComponentsInChildren<Collider>( true ) ).ToArray() ) shape.Destroy();
		Lay( corpse, body, graph, clip, at, yaw );
		if ( corpse.Scene.GetAllComponents<FallenSoldier>().Where( x => !x._isCopy ).OrderByDescending( x => (float)x._age ).ToArray() is { Length: > MostBodies } all ) all[0].GameObject.Destroy();
		return clip.Name;
	}

	/// <summary>Let a copy of someone in a replay fall like he did.</summary>
	internal static void Copy( GameObject thing, SkinnedModelRenderer body, SoldierFigure figure, Vector3 at, float yaw, string clip )
	{
		if ( Mount?.Deaths is not { Graph: { } graph } deaths || (deaths.Get( clip ) ?? deaths.Pick( figure.Pose )) is not { } found ) return;
		// It was heard already
		var fallen = Lay( thing, body, graph, found, at, yaw );
		fallen._isCopy = true;
		fallen._notes = found.Events.Length;
	}

	bool _isCopy;

	static FallenSoldier Lay( GameObject corpse, SkinnedModelRenderer body, Graph graph, ZoneAnimation clip, Vector3 at, float yaw )
	{
		var place = new Transform( at, Rotation.FromYaw( yaw ) );
		corpse.WorldTransform = place;
		corpse.Transform.ClearInterpolation();
		body.WorldTransform = place;
		body.Transform.ClearInterpolation();
		body.UseAnimGraph = true;
		body.Animation.Graph = graph;
		var fallen = corpse.AddComponent<FallenSoldier>();
		(fallen._body, fallen._clip, fallen._facing) = (body, clip, corpse.WorldRotation);
		fallen.Show();
		return fallen;
	}

	void Show()
	{
		_body.Animation.Parameters.Set( ClipGraph.State, _clip.Name );
		_body.Animation.Parameters.Set( ClipGraph.TimeOf( _clip.Name ), _clip.Duration > 0 ? Math.Clamp( _time / _clip.Duration, 0, 1 ) : 1 );
	}

	SceneTrace Trace( Vector3 from, Vector3 to ) => Scene.Trace.Ray( from, to ).WithoutTags( "player", "playercontroller", "npc", "trigger", "playerclip", "ragdoll", "projectile", EnemySoldier.PassableTag ).IgnoreGameObjectHierarchy( GameObject );

	protected override void OnUpdate()
	{
		if ( _over || !_body.IsValid() || _clip is null ) return;
		_time = MathF.Min( _time + Time.Delta, _clip.Duration );
		Show();
		var way = (Vector3)_clip.WayAt( _time );
		var place = WorldPosition;
		var step = _facing * (way - _way).WithZ( 0 );
		_way = way;
		// He stops at walls, but goes on with the rest of it
		if ( !_blocked && !step.IsNearZeroLength )
		{
			var chest = place + Vector3.Up * 30;
			_blocked = Trace( chest, chest + step + step.Normal * 16 ).Run().Hit;
			if ( !_blocked ) place += step;
		}
		var ground = Trace( place + Vector3.Up * StepUp, place + Vector3.Down * 2000 ).Run();
		bool lands = !ground.Hit;
		if ( ground.Hit )
		{
			_falls += Gravity * Time.Delta;
			float drop = place.z - ground.HitPosition.z;
			lands = drop <= MathF.Max( 4, _falls * Time.Delta );
			if ( lands ) _falls = 0;
			place.z = lands ? ground.HitPosition.z : place.z - _falls * Time.Delta;
			// Lie along the hill instead of in it
			if ( lands && Vector3.GetAngle( Vector3.Up, ground.Normal ) is var steep && steep < Slope )
				WorldRotation = Rotation.Slerp( WorldRotation, Rotation.FromToRotation( Vector3.Up, ground.Normal ) * _facing, MathF.Min( 1, Time.Delta * 5 ) );
		}
		WorldPosition = place;
		Sound( ground );
		if ( _time >= _clip.Duration && lands && _sinceOver > 1 ) _over = true;
		if ( _time < _clip.Duration || !lands ) _sinceOver = 0;
	}

	TimeSince _sinceOver = 0;

	/// <summary>The animations say when he hits the ground.</summary>
	void Sound( SceneTraceResult ground )
	{
		for ( ; _notes < _clip.Events.Length && _clip.Events[_notes].Time <= _time; _notes++ )
		{
			if ( Mount?.Sounds is not { } sounds ) continue;
			var (note, kind) = (_clip.Events[_notes].Name, ground.Hit ? Ground.Of( ground.Surface ) : "dirt");
			var size = note.EndsWith( "small" ) ? "small" : "large";
			if ( note.StartsWith( "bodyfall" ) ) sounds.PlayAt( sounds.FirstOf( $"bodyfall_{kind}_{size}", $"bodyfall_dirt_{size}" ), WorldPosition );
			else if ( note.StartsWith( "footstep" ) ) sounds.PlayOn( "step_run", kind, WorldPosition );
		}
	}
}
