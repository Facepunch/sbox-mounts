using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// A local search on traced ground also works on maps without navigation data.
// Only blocked walkers allocate search storage. No routes survive their owner.
internal sealed class WalkerRoute
{
	readonly Component actor;
	internal LevelData.Zone[] Zones { private get; set; }
	readonly bool heavy;
	readonly float stride, rise;
	Vector3 Here => actor.WorldPosition;
	Vector3 Front => actor.WorldRotation * Vector3.Left;
	float nextPlan, nextEdge, yieldUntil, lastProgress, reverseUntil;
	Vector3 destination, start, waypoint, progress, wanted;
	bool backing, failed;
	internal Vector3 TravelDirection => backing ? -Front : Front;
	float yawSpeed;
	internal float PivotRate { get; private set; }
	int count, expanding, direction, pathCount;
	const int Limit = 96;
	struct Node
	{
		internal Vector3 Position;
		internal int Parent, X, Y;
		internal float Cost;
		internal bool Closed;
	}
	Node[] nodes;
	Vector3[] path;

	internal WalkerRoute( Component owner, LevelData.Zone[] footprint, bool large )
	{
		actor = owner;
		Zones = footprint;
		heavy = large;
		stride = heavy ? 540 : 185;
		rise = heavy ? 42 : 18;
		Reset();
	}

	internal void Reset()
	{
		yawSpeed = PivotRate = 0;
		CancelPath();
	}

	void CancelPath()
	{
		pathCount = count = 0;
		nextPlan = nextEdge = yieldUntil = reverseUntil = 0;
		lastProgress = Time.Now;
		progress = actor.IsValid() ? Here : default;
		failed = backing = false;
	}

	static readonly string[] GroundExclusions = ["trigger", "player", "npc"];
	static readonly string[] SweepExclusions = ["trigger"];

	bool Floor( Vector3 point, out float z )
	{
		var ground = actor.Scene.Trace.Ray( point + Vector3.Up * rise, point - Vector3.Up * rise )
			.IgnoreGameObjectHierarchy( actor.GameObject ).WithoutTags( GroundExclusions ).Run();
		z = ground.EndPosition.z;
		return ground.Hit && !ground.StartedSolid && ground.Normal.z >= .72f;
	}

	internal bool Supported( Vector3 point ) => Ground( point, Front, out var floor ) &&
		Sweep( floor, floor, actor.WorldRotation, actor.WorldRotation, false );

	bool Ground( Vector3 point, Vector3 forward, out Vector3 result )
	{
		result = point;
		if ( !Floor( point, out float z ) ) return false;
		result = point.WithZ( z );
		return Footprint( result, forward );
	}

	bool Footprint( Vector3 result, Vector3 forward )
	{
		var across = Vector3.Cross( Vector3.Up, forward ) * (heavy ? 92 : 37);
		var span = forward * (heavy ? 288 : 0);
		for ( int sign = -1; sign <= 1; sign += 2 )
		{
			if ( !Floor( result + across * sign + span, out _ ) ) return false;
			if ( heavy && !Floor( result + across * sign - span, out _ ) ) return false;
		}
		return true;
	}

	bool Sweep( Vector3 a, Vector3 b, Rotation before, Rotation after, bool actual )
	{
		for ( int i = 0; i < Zones.Length; i++ )
		{
			var zone = Zones[i];
			var offset = zone.Base * PcMeshes.Scale;
			if ( actual && heavy && i == 4 && actor is HothWalker walker ) offset = walker.HeadOffset;
			float radius = zone.Radius * PcMeshes.Scale;
			float bottom = offset.z < 1 ? rise * .55f : 0;
			var bounds = new BBox( new Vector3( -radius,-radius,bottom ),
				new Vector3( radius,radius,zone.Height * PcMeshes.Scale ) );
			var trace = actor.Scene.Trace.Box( bounds, a + before * offset, b + after * offset )
				.IgnoreGameObjectHierarchy( actor.GameObject ).WithoutTags( SweepExclusions ).Run();
			if ( !trace.Hit && !trace.StartedSolid ) continue;
			if ( actual && trace.GameObject.IsValid() &&
				(trace.GameObject.GetComponentInParent<HothWalker>().IsValid() ||
				 trace.GameObject.GetComponentInParent<EchoWalker>().IsValid()) )
				yieldUntil = Time.Now + (heavy ? .15f : .55f);
			return false;
		}
		return true;
	}

	bool Edge( Vector3 from, Vector3 step, out Vector3 to )
	{
		var facing = step.WithZ( 0 ).Normal;
		// Search edges are pure probes. Reject a wall or a missing center
		// before spending up to eight more rays on the two footprints.
		to = from + step;
		if ( !Floor( to, out float z ) ) return false;
		to = to.WithZ( z );
		var mid = (from + to) * .5f;
		if ( !Floor( mid, out float midZ ) ) return false;
		var basis = Rotation.LookAt( facing ) * Rotation.FromYaw( -90 );
		return Sweep( from, to, basis, basis, false ) &&
			Footprint( to, facing ) && Footprint( mid.WithZ( midZ ), facing );
	}

	void Begin( Vector3 goal )
	{
		nodes ??= new Node[Limit];
		path ??= new Vector3[Limit];
		start = Here;
		destination = goal;
		nodes[0] = new Node { Position = start, Parent = -1 };
		count = 1;
		expanding = -1;
		pathCount = 0;
		failed = false;
	}

	float Distance( Vector3 p ) => (destination - p).WithZ( 0 ).Length;

	void Finish( int index )
	{
		while ( index > 0 )
		{
			path[pathCount++] = nodes[index].Position;
			index = nodes[index].Parent;
		}
		count = 0;
		if ( pathCount == 0 )
		{
			failed = true;
			nextPlan = Time.Now + 1.2f;
			reverseUntil = Time.Now + 1;
		}
	}

	// Expand only a few edges per decision. Parent links produce a short
	// detour. Validate each real stride again against moving obstacles.
	void Search()
	{
		for ( int budget = 0; budget < 6 && count > 0; ++budget )
		{
			if ( expanding < 0 )
			{
				float best = float.PositiveInfinity;
				for ( int i = 0; i < count; ++i )
				{
					if ( nodes[i].Closed ) continue;
					float score = nodes[i].Cost + Distance( nodes[i].Position );
					if ( score >= best ) continue;
					best = score;
					expanding = i;
				}
				if ( expanding < 0 ) { Finish( 0 ); return; }
				nodes[expanding].Closed = true;
				direction = 0;
				var p = nodes[expanding].Position;
				var delta = (destination - p).WithZ( 0 );
				if ( expanding != 0 && (delta.Length < stride ||
					(Distance( start ) - delta.Length > stride && Edge( p, delta.Normal * stride, out _ ))) )
				{
					Finish( expanding );
					return;
				}
			}
			int parent = expanding;
			var current = nodes[parent];
			int dx = direction is 7 or 0 or 1 ? 1 : direction is 3 or 4 or 5 ? -1 : 0;
			int dy = direction is 1 or 2 or 3 ? 1 : direction is 5 or 6 or 7 ? -1 : 0;
			if ( ++direction == 8 ) expanding = -1;
			int x = current.X + dx, y = current.Y + dy;
			int index = 0;
			while ( index < count && (nodes[index].X != x || nodes[index].Y != y) ) index++;
			var step = new Vector3( dx, dy, 0 ) * stride;
			float cost = current.Cost + step.Length;
			if ( index < count && (nodes[index].Closed || nodes[index].Cost <= cost) ) continue;
			if ( !Edge( current.Position, step, out var end ) ) continue;
			nodes[index] = new Node { X = x, Y = y, Position = end, Cost = cost, Parent = parent };
			if ( index == count && ++count == Limit )
			{
				int closest = 0;
				for ( int j = 1; j < count; ++j )
					if ( Distance( nodes[j].Position ) < Distance( nodes[closest].Position ) ) closest = j;
				Finish( closest );
				return;
			}
		}
	}

	internal bool Steer( Vector3 goal, Vector3 face, bool stop, bool retreat, float dt, bool tethered )
	{
		PivotRate = 0;
		float now = Time.Now;
		if ( now < yieldUntil ) return false;
		if ( now < reverseUntil )
		{
			backing = true;
			return true;
		}
		if ( stop )
		{
			CancelPath();
			wanted = face;
		}
		else
		{
			if ( (goal - destination).WithZ( 0 ).Length > 2 * stride && count == 0 && pathCount > 0 ) Reset();
			if ( count > 0 )
			{
				Search();
				if ( count > 0 ) return false;
			}
			while ( pathCount > 0 && (path[pathCount-1] - Here).WithZ( 0 ).Length < stride * .22f ) pathCount--;
			waypoint = pathCount > 0 ? path[pathCount-1] : goal;
			var delta = (waypoint - Here).WithZ( 0 );
			if ( delta.Length < 5 ) return false;
			wanted = delta.Normal;
			if ( now >= nextEdge && now >= nextPlan && pathCount == 0 )
			{
				nextEdge = now + .32f;
				if ( !Edge( Here, wanted * Math.Min( delta.Length, stride ), out _ ) )
				{
					Begin( goal );
					return false;
				}
				failed = false;
			}
			if ( failed && now >= reverseUntil ) return false;
		}
		backing = retreat && wanted.Dot( Front ) < -.85f && pathCount == 0;
		if ( backing ) wanted = -wanted;
		float error = MathF.Atan2( Vector3.Cross( Front, wanted ).z, Front.Dot( wanted ) ) * (180 / MathF.PI);
		if ( !tethered && Math.Abs( error ) > .25f )
		{
			float limit = heavy ? 20 : 100;
			float angle = WalkerTurn.Step( ref yawSpeed, error, dt, limit, heavy ? .45f : .18f );
			var rotation = Rotation.FromYaw( angle ) * actor.WorldRotation;
			if ( Ground( Here, rotation * Vector3.Left, out _ ) &&
				Sweep( Here, Here, actor.WorldRotation, rotation, true ) )
			{
				actor.WorldRotation = rotation;
				PivotRate = Math.Abs( yawSpeed ) / limit;
			}
			else
			{
				yawSpeed = 0;
				reverseUntil = now + 1;
				pathCount = 0;
				nextEdge = now + 1;
				return false;
			}
		}
		else yawSpeed = 0;
		if ( stop || Math.Abs( error ) > (heavy ? 26 : 38) )
		{
			lastProgress = now;
			return false;
		}
		if ( (Here-progress).Length > 24 ) { progress = Here; lastProgress = now; }
		else if ( now - lastProgress > 2 )
		{
			lastProgress = now;
			Begin( goal );
			return false;
		}
		return true;
	}

	internal int Advance( float distance )
	{
		if ( distance <= 0 ) return 0;
		var next = Here + Front * (backing ? -distance : distance);
		if ( !Ground( next, Front, out var end ) || !Sweep( Here, end, actor.WorldRotation, actor.WorldRotation, true ) )
		{
			pathCount = 0;
			nextEdge = 0;
			return 0;
		}
		actor.WorldPosition = end;
		return backing ? -1 : 1;
	}
}
