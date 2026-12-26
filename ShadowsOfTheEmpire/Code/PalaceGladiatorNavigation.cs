using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

public sealed partial class PalaceGladiator
{
	int nextNode = -1;
	Vector3 aim, goal;
	float searchSign = 1;
	readonly int[] rank = new int[8], predecessor = new int[52];
	readonly float[] cost = new float[52];
	readonly bool[] visited = new bool[52];
	static float DeltaYaw( float desired, float current ) => (desired - current + 540) % 360 - 180;
	Vector3 Target => Standalone ? pursuit.Last / Unit : GameObject.Parent.WorldTransform.PointToLocal( victim.WorldPosition ) / Unit;
	Vector3 Eye => WorldPosition + Vector3.Up * ((Phase == 1 ? 15 : 20) * Unit);
	bool Visible() => (Phase != 0 || facing >= .5f) && EchoPursuit.Clear( this, Eye, victim,
		victim.WorldPosition + Vector3.Up * (2 * (ImperialTargets.Center( victim ).z - victim.WorldPosition.z)) );

	void Move()
	{
		beam?.Stop();
		beam = null;
		ai.State = 0;
		ai.Counter = (int)(30 + 30 * Roll());
		aim = LocalRotation.Left;
		if ( Phase == 0 ) Play( 1 );
	}

	void Decide()
	{
		if ( Standalone )
		{
			var prior = pursuit.Enemy;
			pursuit.Update( this, Eye, radio.Contact.Current( this ) ? radio.Contact.Enemy : null );
			victim = pursuit.Enemy;
			if ( prior != victim && ai.State != 0 ) Move();
			if ( pursuit.Seen ) radio.Broadcast( this, victim, true );
		}
		else victim = ImperialTargets.Nearest( this, Eye, Vector3.Zero, -1, float.MaxValue, true, true );
		if ( !victim.IsValid() ) { StopLoops(); return; }
		Vector3 delta = Target - LocalPosition / Unit;
		range = delta.Length;
		facing = delta.Normal.Dot( LocalRotation.Left );
		bool sight = (!Standalone || pursuit.Seen) && Visible();
		if ( Standalone && !sight && ai.State is 5 or 8 ) Move();
		switch ( ai.State )
		{
			case 0 when Phase == 0:
				if ( Motion == 3 && EndOfClip ) Play( 1 );
				if ( --ai.Counter <= 0 )
				{
					if ( facing > .5f && sight )
					{
						if ( range <= 20 ) Attack( 5 ); else Move();
					}
				}
				else if ( (!Standalone || sight) && facing > .5f && range < 60 && (Math.Abs( Frame ) <= .5f || Math.Abs( Frame - 22 ) <= .5f) ) Attack( 8 );
				break;
			case 0 when Phase == 1:
				if ( Standalone && !sight ) goal = Target;
				if ( sight )
				{
					goal = Target.WithZ( LocalPosition.z / Unit );
					if ( range <= 40 ) Attack( 5 ); else Move();
				}
				break;
			case 0:
				if ( sight ) Attack( 5 );
				else if ( --ai.Counter <= 0 )
				{
					if ( facing > .5f ) Roll();
					Move();
				}
				else if ( nextNode < 0 || (goal - LocalPosition / Unit).WithZ( 0 ).Length <= 1 )
				{
					if ( Standalone ) { goal = Target; nextNode = 0; break; }
					int node = Hop();
					if ( node == nextNode ) Attack( 5 );
					else
					{
						nextNode = node;
						goal = FootLevel.Gladiator.Nodes[node];
						var desired = (goal - LocalPosition / Unit).WithZ( 0 );
						if ( Math.Abs( DeltaYaw( desired.EulerAngles.yaw, LocalRotation.Left.EulerAngles.yaw ) ) > 5 )
						{
							if ( Roll() > .9f ) Move();
							else ai.State = 7;
						}
					}
				}
				break;
			case 5:
				if ( EndOfClip && --ai.Counter <= 0 )
				{
					if ( !sight ) { Move(); Play( 3 ); }
					else if ( Phase == 1 && range > 90 ) Move();
					else Attack( 5 );
				}
				break;
			case 8:
				if ( facing < .5f || range > 90 ) Move();
				if ( --ai.Counter <= 0 ) Attack( 8 );
				break;
		}
		Engine();
		if ( ai.State != 7 && !(Phase == 0 && ai.State is 5 or 8 && mode == 0) && !(Phase == 1 && ai.State == 0 && !sight) )
			TrackTarget();
		if ( ai.State is 5 or 8 ) Weapons();
		else if ( ai.State == 0 || ai.State == 7 ) Travel( sight );
		if ( Phase == 0 && range < 5 ) Encounter.Impact( GameObject, victim.GameObject, WorldPosition, WorldPosition, .5f );
	}

	// 45D1F0 projected angular corrections, 460F46 removes pitch.
	void TrackTarget()
	{
		var center = Standalone ? pursuit.Last : GameObject.Parent.WorldTransform.PointToLocal( ImperialTargets.Center( victim ) );
		var wanted = (center - LocalPosition - Vector3.Up * (20 * Unit)).Normal;
		var side = new Vector3( aim.y, -aim.x, 0 ).Normal;
		var up = side.Cross( aim ).Normal;
		float rate = Phase switch { 0 => 1, 1 => 3, _ => 6 };
		aim = (aim + (up * (wanted.z - aim.z) - side * (aim.x * wanted.y - aim.y * wanted.x)) * (rate * Dt)).Normal;
		if ( aim.WithZ( 0 ).LengthSquared > 0 ) LocalRotation = Rotation.FromYaw( aim.EulerAngles.yaw - 90 );
	}

	void Travel( bool sight )
	{
		Vector3 to = (goal - LocalPosition / Unit).WithZ( 0 );
		float speed = Phase switch { 0 => Motion is 2 or 3 ? 0 : 3, 1 => 9, _ => 18 };
		float angle = DeltaYaw( to.EulerAngles.yaw, LocalRotation.Left.EulerAngles.yaw );
		if ( ai.State == 7 )
		{
			if ( facing >= .5f && sight ) Attack( 5 );
			else if ( Math.Abs( angle ) <= 12 )
			{
				LocalRotation = Rotation.FromYaw( to.EulerAngles.yaw - 90 );
				Move();
			}
			else LocalRotation = Rotation.FromYaw( Math.Clamp( angle, -12, 12 ) ) * LocalRotation;
			return;
		}
		if ( Phase == 1 )
		{
			if ( to.Length > 1 )
			{
				LocalRotation = Rotation.FromYaw( Math.Abs( angle ) > 6 ? Math.Clamp( angle, -3.6f, 3.6f ) : angle ) * LocalRotation;
			}
			else
			{
				float heading = LocalRotation.Angles().yaw + 3.6f * searchSign;
				if ( heading > 179 ) searchSign = -1;
				if ( heading < -179 ) searchSign = 1;
				LocalRotation = Rotation.FromYaw( Math.Clamp( heading, -179, 179 ) );
				aim = LocalRotation.Left;
				return;
			}
		}
		if ( Phase == 2 )
		{
			if ( nextNode < 0 || sight ) return;
			if ( to.Length < 1 )
			{
				if ( Math.Abs( angle ) > 12 ) ai.State = 7;
				return;
			}
			LocalRotation = Rotation.FromYaw( to.EulerAngles.yaw - 90 );
			speed = Math.Min( speed, to.Length / Dt );
		}
		if ( Standalone )
		{
			if ( speed > 0 ) pursuit.Advance( this, LocalRotation.Left * (speed * Unit * Dt),
				(Phase == 2 ? 3 : 5)*Unit, (Phase == 2 ? 6 : 20)*Unit, ref ground, Encounter, pursuit.Last );
			return;
		}
		var next = LocalPosition + LocalRotation.Left * (speed * Unit * Dt);
		if ( Phase == 1 )
		{
			var center = new Vector3( 31, -34, 123 );
			var radial = (next / Unit - center).WithZ( 0 );
			if ( radial.Length > 63 ) next = ((center + radial.Normal * 63) * Unit).WithZ( next.z );
			radial = (goal - center).WithZ( 0 );
			if ( radial.Length >= 63 ) goal = (center + radial.Normal * 61).WithZ( goal.z );
		}
		if ( !Scene.Trace.Ray( WorldPosition, GameObject.Parent.WorldTransform.PointToWorld( next ) )
			.IgnoreGameObjectHierarchy( GameObject ).Run().Hit ) LocalPosition = next;
	}

	// 43F970 ranks by unmodified XYZ. Probe from target midpoint only after ranking.
	int Rank( Vector3 point )
	{
		var nodes = FootLevel.Gladiator.Nodes;
		Array.Fill( cost, 100000f );
		Array.Clear( rank );
		for ( int i = 0; i < nodes.Length; ++i )
		{
			float distance = (nodes[i] - point).Length;
			int j = 0;
			while ( j < 8 && cost[j] <= distance ) ++j;
			if ( j == 8 ) continue;
			for ( int k = 7; k > j; --k ) { cost[k] = cost[k - 1]; rank[k] = rank[k - 1]; }
			cost[j] = distance;
			rank[j] = i;
		}
		return rank[0];
	}

	int Hop()
	{
		var bank = FootLevel.Gladiator;
		int start = Rank( LocalPosition / Unit ), end = Rank( Target );
		var eye = ImperialTargets.Center( victim );
		foreach ( int i in rank )
		{
			var at = GameObject.Parent.WorldTransform.PointToWorld( (bank.Nodes[i] + Vector3.Up * 3) * Unit );
			if ( Scene.Trace.Ray( eye, at ).IgnoreGameObjectHierarchy( victim.GameObject ).Run().Hit ) continue;
			end = i;
			break;
		}
		return FirstHop( bank.Nodes, bank.Edges, start, end, visited, predecessor, cost );
	}

	internal static int FirstHop( Vector3[] nodes, int[] edges, int start, int end, bool[] seen, int[] previous, float[] costs )
	{
		Array.Fill( costs, 100000f );
		Array.Clear( seen );
		Array.Fill( previous, 9999 );
		costs[start] = 0;
		int current = start;
		while ( current != end )
		{
			seen[current] = true;
			bool empty = true;
			for ( int j = 0; j < 8; ++j )
			{
				int i = edges[current * 8 + j];
				if ( i == 9999 ) continue;
				empty = false;
				if ( seen[i] ) continue;
				float d = costs[current] + (nodes[i] - nodes[current]).Length;
				if ( d >= costs[i] ) continue;
				previous[i] = current;
				costs[i] = d;
			}
			if ( empty ) return start;
			float best = 100000;
			int next = -1;
			for ( int i = 0; i < nodes.Length; ++i )
				if ( !seen[i] && costs[i] < best ) { best = costs[i]; next = i; }
			if ( next == -1 ) return start;
			current = next;
		}
		if ( current == start ) return start;
		while ( previous[current] != start ) current = previous[current];
		return current;
	}
}
