using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// Attach at the ATAT simulation origin. The NPC owns animation and death.
public sealed class WalkerTowTarget : Component
{
	[Sync( SyncFlags.FromHost )] public bool Tripped { get; private set; }
	internal int Cables { get; set; }
	internal bool Tethered => Cables > 0;
	public event Action Trip;
	internal void KnockDown()
	{
		if ( Tripped ) return;
		Tripped = true;
		Trip?.Invoke();
	}
	protected override void OnDestroy() => Trip = null;
}

internal sealed class TowCable
{
	const float S = PcMeshes.Scale;
	readonly Vector3[] nodes = new Vector3[9];
	readonly Vector3[] samples = new Vector3[11];
	readonly GameObject[] segments = new GameObject[32];
	Model model;
	WalkerTowTarget target;
	int direction, corner, rendered;
	bool held;
	float release, progress, lockout;
	internal int Count { get; private set; }
	internal int Ammo { get; private set; } = 3;
	internal bool Attached { get; private set; }

	internal TowCable( Model cable ) => model = cable;
	internal WalkerTowTarget Anchor => Attached ? target : null;
	internal int Direction => direction;
	internal void Resume( int ammo, bool attached, WalkerTowTarget anchor, int turn )
	{
		Ammo = ammo;
		if ( !attached || !anchor.IsValid() || Count == 0 ) return;
		target = anchor;
		target.Cables++;
		Attached = true;
		direction = turn;
		var last = nodes[Count-1];
		corner = last.x > 0 ? (last.y > 0 ? 0 : 3) : (last.y > 0 ? 1 : 2);
	}

	internal void Rebind( Model cable )
	{
		model = cable;
		foreach ( var segment in segments )
			if ( segment.IsValid() ) segment.GetComponent<ModelRenderer>( true ).Model = cable;
	}
	static Vector3 Corner( int i ) => new( i is 0 or 3 ? 34 : -34, i < 2 ? 14.5f : -14.5f, 0 );

	// 474080. Side of the walker, horizontal separation and rear-facing cone.
	internal static int Select( Vector3 offset, Vector3 forward )
	{
		if ( offset.z > 54 || Math.Abs( offset.y ) <= 14.5f ) return -1;
		float distance = 170;
		int best = -1;
		for ( int i = 0; i < 4; ++i )
		{
			var point = Corner( i );
			if ( point.y * offset.y <= 0 ) continue;
			var diff = (point - offset).WithZ( 0 );
			if ( diff.Length >= distance || -diff.Normal.Dot( forward ) <= 0.1f ) continue;
			best = i;
			distance = diff.Length;
		}
		return best;
	}

	internal float MessageUntil { get; private set; }
	internal bool Lost { get; private set; }

	void Release( bool tripped = false )
	{
		if ( Attached && target.IsValid() ) target.Cables--;
		Attached = false;
		release = 3;
		Lost = !tripped;
		MessageUntil = tripped ? 0 : Time.Now + 2;
	}

	internal void Clear()
	{
		if ( Attached ) Release();
		for ( int i = 0; i < rendered; i++ ) segments[i].Enabled = false;
		rendered = Count = 0;
		target = null;
		Attached = held = false;
		MessageUntil = 0;
	}

	internal void Destroy()
	{
		if ( Attached ) Release();
		foreach ( var part in segments ) if ( part.IsValid() ) part.Destroy();
		target = null;
	}

	void Draw( Vector3 from, Vector3 to, int index )
	{
		if ( !segments[index].IsValid() )
		{
			var part = segments[index] = new GameObject( false, "Spdr cable" );
			part.AddComponent<ModelRenderer>().Model = model;
		}
		var obj = segments[index];
		var axis = basis * (to - from);
		obj.WorldPosition = origin + basis * (from * S);
		if ( axis.LengthSquared <= 0 ) { obj.Enabled = false; return; }
		obj.WorldRotation = Rotation.LookAt( axis ) * Rotation.FromYaw( -90 );
		obj.WorldScale = new Vector3( 1, axis.Length, 1 );
		obj.Enabled = true;
	}

	// 401490 midpoint refinement, from endpoints and control point.
	int Curve( int index, Vector3 a, Vector3 b, Vector3 c, int n, float fraction )
	{
		if ( n == 1 ) { Draw( a, b, index ); return index + 1; }
		samples[0] = a;
		samples[1] = (a + (b+c)*0.5f)*0.5f;
		samples[2] = (b + (a+c)*0.5f)*0.5f;
		samples[3] = b;
		for ( int j = 3; j < n; ++j )
		{
			samples[j+1] = b;
			for ( int i = j; i >= 1; --i ) samples[i] = (samples[i-1] + samples[i])*0.5f;
		}
		int count = (int)(fraction * n);
		for ( int i = 0; i < count; ++i ) Draw( samples[i], samples[i+1], index++ );
		return index;
	}

	internal void Publish( NetList<Vector3> knots, out Vector3 start, out Rotation rotation,
		out Vector3 end, out Vector3 bend, out float fraction )
	{
		start = origin;
		rotation = basis;
		end = tail;
		bend = control;
		fraction = progress;
		// A new hook can replace a released cable without an intervening empty snapshot.
		if ( knots.Count > Count ) knots.Clear();
		for ( int i = 0; i < Count; ++i )
		{
			if ( knots.Count <= i ) knots.Add( nodes[i] );
			else if ( knots[i] != nodes[i] ) knots[i] = nodes[i];
		}
	}

	internal void Mirror( NetList<Vector3> knots, Vector3 start, Rotation rotation,
		Vector3 end, Vector3 bend, float fraction )
	{
		if ( knots.Count is < 1 or > 9 || fraction <= 0 )
		{
			if ( Count > 0 ) Clear();
			return;
		}
		Count = knots.Count;
		for ( int i = 0; i < Count; ++i ) nodes[i] = knots[i];
		origin = start;
		basis = rotation;
		tail = end;
		control = bend;
		progress = Math.Min( fraction, 1 );
		Render();
	}

	internal void Update( Snowspeeder ship, bool down, float dt )
	{
		bool press = down && !held;
		held = down;
		release -= dt;
		lockout -= dt;
		if ( !target.IsValid() && Count > 0 ) Clear();
		if ( press && !Attached && Ammo > 0 && release <= 0 && lockout <= 0 )
		{
			float best = float.PositiveInfinity;
			target = null;
			foreach ( var candidate in ship.Scene.GetAllComponents<WalkerTowTarget>() )
			{
				float d = (candidate.WorldPosition - ship.WorldPosition).LengthSquared;
				if ( candidate.Tripped || d <= 0 || d >= best ) continue;
				best = d;
				target = candidate;
			}
			if ( target.IsValid() )
			{
				Follow();
				var offset = basis.Inverse * (ship.WorldPosition - origin) / S;
				corner = Select( offset, basis.Inverse * ship.WorldRotation.Forward );
				if ( corner < 0 ) ship.Cue( 0 );
				else
				{
					Ammo--;
					Lost = false;
					MessageUntil = Time.Now + 4;
					Count = 1;
					Attached = true;
					target.Cables++;
					progress = direction = 0;
					nodes[0] = Corner( corner ).WithZ( offset.z * 0.5f );
					ship.Cue( 1 );
				}
			}
		}
		if ( Count == 0 ) return;
		if ( !Attached && release <= 0 ) { Clear(); return; }
		if ( Attached ) Follow();
		var pos = basis.Inverse * (ship.WorldPosition - origin) / S;
		var forward = basis.Inverse * ship.WorldRotation.Forward;
		var hitch = pos - forward * 5;
		var anchor = nodes[Count-1];
		var delta = anchor - hitch;
		control = (hitch - forward * delta.Length).WithZ( (anchor.z + hitch.z) * 0.5f );
		if ( progress < 1 && (progress += 2 * dt) >= 1 ) { progress = 1; ship.Cue( 2 ); }
		if ( Attached )
		{
			bool inside = Math.Abs( hitch.x ) <= 34 && Math.Abs( hitch.y ) <= 14.5f;
			var tangent = (control + anchor) * 0.5f - hitch;
			if ( target.Tripped || delta.Length > 170 || hitch.z > 66 ||
				(inside && Count > 3) || forward.Dot( tangent ) > 0 ) Release();
			else if ( (corner is 0 or 3 ? delta.x > 0 : delta.x < 0) &&
				(corner < 2 ? delta.y > 0 : delta.y < 0) )
			{
				int turn = ((Math.Abs( delta.x ) > Math.Abs( delta.y )) == ((corner & 1) == 0)) ? 1 : -1;
				if ( direction != 0 && direction != turn ) Release();
				else if ( Count >= 9 )
				{
					target.GetComponent<HothWalker>()?.CableTrip( ship.Mission );
					target.KnockDown();
					ship.Cue( 3 );
					lockout = 6;
					Release( true );
				}
				else
				{
					direction = turn;
					corner = (corner + turn + 4) % 4;
					nodes[Count++] = Corner( corner ).WithZ( (anchor.z + pos.z) * 0.5f );
				}
			}
		}
		if ( Attached ) tail = hitch;
		else
		{
			for ( int i = 0; i < Count - 1; i++ ) nodes[i].z = Math.Max( 0, nodes[i].z - 10*dt );
			tail.z = Math.Max( 0, tail.z - 20*dt );
		}
		Render();
	}

	void Render()
	{
		int used = 0;
		for ( int i = 1; i < Count; i++ )
		{
			var a = nodes[i-1];
			var b = nodes[i];
			bool side = a.x == b.x;
			var bend = (a+b)*0.5f + Vector3.Forward * (a.x > 0 ? 30 : -30);
			used = Curve( used, a, b, bend, side ? 4 : 1, 1 );
		}
		used = Curve( used, tail, nodes[Count-1], control, 10, progress );
		for ( int i = used; i < rendered; i++ ) segments[i].Enabled = false;
		rendered = used;
	}

	Vector3 tail, origin, control;
	Rotation basis;

	// The PC wrap rectangle runs along X. The retail mesh faces +Y.
	// Keep all nine knots local and freeze the frame on cable release.
	void Follow()
	{
		origin = target.WorldPosition;
		basis = target.WorldRotation * Rotation.FromYaw( -90 );
	}
}
