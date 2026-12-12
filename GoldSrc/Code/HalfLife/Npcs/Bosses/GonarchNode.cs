using GoldSrc.Bsp;
using GoldSrc.Maps;
using Sandbox.Npcs.Layers;

namespace GoldSrc.HalfLife;

public sealed class GonarchNode : MapEntity
{
	[Property] public float Radius { get; set; }
	[Property] public float StageHealth { get; set; }
	[Property] public float Delay { get; set; }
	[Property] public bool Run { get; set; }
	[Property] public bool Wait { get; set; }
	[Property] public string BeforeMove { get; set; }
	[Property] public string OnArrival { get; set; }
	[Property] public string ReachTarget { get; set; }

	internal static GonarchNode Create( Entity entity )
	{
		var node = MapBuilder.CreatePoint( entity ).AddComponent<GonarchNode>();
		node.Radius = entity.GetFloat( "radius" );
		node.StageHealth = entity.GetFloat( "health" );
		node.Delay = entity.GetFloat( "reachdelay" );
		node.Run = (entity.SpawnFlags & 1) != 0;
		node.Wait = (entity.SpawnFlags & 2) != 0;
		node.BeforeMove = entity.GetString( "presequence" );
		node.OnArrival = entity.GetString( "reachsequence" );
		node.ReachTarget = entity.GetString( "reachtarget" );
		return node;
	}
}

public sealed partial class Gonarch : Component.ICollisionListener
{
	// Persist the name through landmark transfers. The next BSP supplies its own node objects.
	[Property] public string PathNode { get; set; }
	[Property] public bool HoldingNode { get; set; }
	internal enum Step { Approach, Wait, Finish }
	Step _step;
	GonarchNode _node;
	TimeUntil _wait;
	bool _fired;
	Collider _clip;
	bool _standingOnClip;

	internal sealed record SavedRoute( string Node, bool Holding, float MaxHealth, Step? Progress, float Wait, bool Fired );

	internal override SavedState CaptureState()
	{
		var state = base.CaptureState();
		state.Route = new( PathNode, HoldingNode, MaxHealth, _node.IsValid() ? _step : null, _wait.Relative, _fired );
		return state;
	}

	internal override void RestoreState( SavedState saved, MapState map, PlayerController player )
	{
		base.RestoreState( saved, map, player );
		if ( saved.Route is not { } route ) return;
		PathNode = route.Node;
		HoldingNode = route.Holding;
		MaxHealth = route.MaxHealth;
		_node = route.Progress.HasValue ? map.Find( PathNode ) as GonarchNode : null;
		_step = route.Progress.GetValueOrDefault();
		_wait = route.Wait;
		_fired = route.Fired;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || Health <= 0 || PhysicsCarrier.IsValid() ) return;
		if ( !_standingOnClip || _clip.IsValid() && _clip.Active ) return;
		var body = GetComponent<Rigidbody>();
		if ( !body.IsValid() || body.PhysicsBody is not { } hull || body.Velocity.z >= 0 ) return;

		// Land the standing slidebox on the next floor when the route drops out from under it.
		var to = WorldPosition + (body.Velocity + Scene.PhysicsWorld.Gravity * Time.Delta) * Time.Delta;
		var tr = Scene.Trace.Body( hull, WorldTransform, to ).IgnoreGameObjectHierarchy( GameObject ).WithTag( "world" ).Run();
		if ( !tr.Hit || tr.StartedSolid || tr.Normal.z < 0.7f ) return;
		WorldPosition = tr.EndPosition;
		Launch( Vector3.Zero );
		_standingOnClip = false;
	}

	void ICollisionListener.OnCollisionUpdate( Collision collision )
	{
		if ( !Networking.IsHost || collision.Other.Collider is not { } collider || !collider.GameObject.Tags.Has( MonsterClip.BrushTag ) ) return;
		_clip = collider;
		// The navigation mesh has no floor here. Keep the physical hull on the brush when the NPC lands.
		if ( Movement is NavigationLayer navigation ) navigation.MovementMode = NavigationLayer.MovementModes.Physics;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost ) return;
		if ( !IsAirborne || PhysicsCarrier.IsValid() || Health <= 0 || !Sandbox.Npcs.NpcConVars.Enabled )
		{
			_standingOnClip = false;
			return;
		}
		if ( !_clip.IsValid() || !_clip.Active ) return;

		// The authored route can cross a monster-only floor. It supports the hull but is
		// invisible to ground traces and the navigation mesh.
		var foot = WorldPosition;
		_standingOnClip = _clip.FindClosestPoint( foot + Vector3.Up * 4 ).DistanceSquared( foot ) <= 1;
		if ( _standingOnClip )
			FollowNode( GetComponent<Rigidbody>() );
	}

	static float HealthFactor => SuitItem.Skill switch { <= 1 => 1, 2 => 1.5f, _ => 2 };

	internal override void ConfigureMapEntity( Entity entity )
	{
		PathNode = entity.GetString( "netname" );
		Health = MaxHealth = 150 * HealthFactor;
	}

	protected override void Think() => FollowNode( null );

	void FollowNode( Rigidbody clipBody )
	{
		if ( string.IsNullOrEmpty( PathNode ) || HoldingNode || RestSequence is null )
		{
			base.Think();
			return;
		}
		if ( AdvanceAction() ) return;
		if ( !_node.IsValid() )
		{
			var marker = GetComponent<Monster>();
			if ( !marker.IsValid() || !marker.Map.IsValid() ) return;
			_node = marker.Map.Find( PathNode ) as GonarchNode;
			if ( !_node.IsValid() )
			{
				PathNode = null;
				return;
			}
			Movement?.Stop();
			_step = Step.Approach;
			_fired = false;
			if ( PlayAnimation( _node.BeforeMove ) ) return;
		}
		if ( _step == Step.Approach )
		{
			var radius = System.Math.Max( 2, _node.Radius );
			if ( (_node.WorldPosition - WorldPosition).WithZ( 0 ).Length > radius )
			{
				if ( !Movement.IsValid() ) return;
				if ( clipBody.IsValid() )
				{
					var direction = (_node.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
					WorldRotation = Rotation.LookAt( direction );
					clipBody.Velocity = (direction * NodeSpeed()).WithZ( clipBody.Velocity.z );
					return;
				}
				if ( Movement.Status == MovementLayer.MovementStatus.Moving ) return;
				MoveToward( _node.WorldPosition, radius * 0.75f, NodeSpeed() / Definition.Speed );
				return;
			}
			Movement?.Stop();
			if ( clipBody.IsValid() ) clipBody.Velocity = Vector3.Up * clipBody.Velocity.z;
			if ( _node.WorldRotation.Yaw() != 0 ) WorldRotation = _node.WorldRotation;
			_wait = _node.Delay;
			_step = Step.Wait;
		}
		if ( _step == Step.Wait )
		{
			if ( _node.Wait || _wait > 0 ) return;
			_step = Step.Finish;
			if ( PlayAnimation( _node.OnArrival ) ) return;
		}
		PathNode = _node.Target;
		HoldingNode = _node.StageHealth > 0;
		if ( HoldingNode ) Health = MaxHealth = _node.StageHealth * HealthFactor;
		FireReachTarget();
		_node = null;
	}

	float NodeSpeed() => Activity( _node.Run ? Run : Walk ) is { GroundSpeed: > 0 } gait ? gait.GroundSpeed : Definition.Speed;

	void FireReachTarget()
	{
		if ( _fired || !_node.IsValid() ) return;
		_fired = true;
		if ( !string.IsNullOrEmpty( _node.ReachTarget ) ) GetComponent<Monster>()?.FireNamedTarget( _node.ReachTarget );
	}
}
