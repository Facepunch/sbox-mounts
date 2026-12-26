using Sandbox;
using System;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

// One host simulation per campaign run. Positions in PC units, relative
// to the scene root. The slot survives recycling, the NPC does not.
public sealed partial class SkyFighters : Component
{
	const float Unit = PcMeshes.Scale;
	[Property] public int Level { get; set; }
	[Property] public int[] Roles { get; set; }
	[Property] public Model[] Near { get; set; }
	[Property] public Model[] Far { get; set; }
	[Property] public Model EnemyBolt { get; set; }
	[Property] public Model EscortBolt { get; set; }
	[Property] public Model[] Blast { get; set; }
	[Property] public Vector3[] Offsets { get; set; }
	[Property] public Vector4[] Weave { get; set; }
	public float BombWarning { get; private set; }
	public int Kills { get; private set; }
	internal bool Engaged { get; private set; }
	bool Chase => Level == 29;
	SkyMission mission;
	Outrider ship;
	Slot[] slots;
	float empty, elapsed;
	Vector3 origin;
	int node;
	float Roll() => mission.Roll();

	sealed class Slot( int index, int role )
	{
		internal readonly int Index = index, Role = role;
		internal int State = -2, Leader = -1;
		internal Vector3 Point, Formation, Heading = Vector3.Left, Up = Vector3.Up;
		internal Rotation Rotation = global::Rotation.FromYaw( 90 );
		internal int Generation;
		internal float Hp, Delay, Death, Spin, Shift, Turn;
		internal SkyCursor Cursor;
		internal float Rate = .9f, Phase, Swing, Remaining;
		internal Vector3 Offset, Ahead;
		internal Vector4 Weave;
		internal GameObject Body;
		internal SphereCollider Shape;
		internal SkyFighter Npc;
		internal Component Target;
		internal bool Friendly => Role is 4 or 8;
	}

	SkyMotion motion;
	protected override void OnStart()
	{
		if ( !Scene.IsEditor && Networking.IsHost && Networking.IsActive ) motion = SkyMotion.Create( this );
	}

	void EnsureSlots()
	{
		if ( slots != null ) return;
		slots = new Slot[Roles.Length];
		for ( int i=0; i<slots.Length; ++i ) slots[i] = new Slot( i, Roles[i] );
	}

	internal void Publish( NetDictionary<int, Transform> poses, NetDictionary<int, Vector3> states )
	{
		if ( slots == null ) return;
		foreach ( var s in slots )
		{
			if ( !s.Body.IsValid() )
			{
				if ( poses.ContainsKey( s.Index ) ) poses.Remove( s.Index );
				if ( states.ContainsKey( s.Index ) ) states.Remove( s.Index );
				continue;
			}
			var pose = s.Body.LocalTransform;
			if ( !poses.TryGetValue( s.Index, out var last ) || !pose.Equals( last ) ) poses[s.Index] = pose;
			// Role 8 can retain a solid hull at zero HP. State determines retirement.
			var state = new Vector3( s.Hp, s.State, s.Generation );
			if ( !states.TryGetValue( s.Index, out var lastState ) || !state.Equals( lastState ) ) states[s.Index] = state;
		}
	}

	internal void Restore( NetDictionary<int, Transform> poses, NetDictionary<int, Vector3> states, float warning, int kills )
	{
		if ( Networking.IsHost || Roles == null || Near == null || Far == null ) return;
		EnsureSlots();
		BombWarning = warning;
		Kills = kills;
		foreach ( var s in slots )
		{
			if ( !poses.TryGetValue( s.Index, out var pose ) || !states.TryGetValue( s.Index, out var state ) )
			{
				if ( s.Body.IsValid() ) s.Body.Destroy();
				s.Body = null;
				s.Shape = null;
				s.State = -2;
				continue;
			}
			bool fresh = !s.Body.IsValid() || s.Generation != (int)state.z;
			if ( fresh )
			{
				if ( s.Body.IsValid() ) s.Body.Destroy();
				Spawn( s, (int)state.x );
				s.Generation = (int)state.z;
			}
			if ( fresh || !s.Body.LocalTransform.Equals( pose ) ) s.Body.LocalTransform = pose;
			s.Hp = state.x;
			s.State = (int)state.y;
			if ( s.Shape.Enabled != (s.State >= 0) ) s.Shape.Enabled = s.State >= 0;
			if ( fresh ) s.Body.Transform.ClearInterpolation();
		}
	}

	internal void Suspend()
	{
		Engaged = false;
		if ( slots != null ) foreach ( var s in slots ) s.Target = null;
	}

	internal void Step( Outrider player, Vector3 velocity, bool stationAllowsFighters, int courseNode, float dt )
	{
		if ( !Networking.IsHost ) return;
		mission ??= GetComponent<SkyMission>();
		ship = player;
		// The mission already owns the station. A map swap can detach the
		// seats before the last occupied ship update has returned.
		Engaged = (Chase || stationAllowsFighters) && mission.IsValid() && player.IsValid() && player.Health > 0 &&
			(player.Cockpit.IsValid() && player.Cockpit.IsOccupied || player.Gunner.IsValid() && player.Gunner.IsOccupied);
		if ( !Engaged )
		{
			if ( slots != null ) foreach ( var s in slots ) s.Target = null;
			return;
		}
		EnsureSlots();
		node = courseNode;
		origin = WorldTransform.PointToLocal( ship.WorldPosition ) / Unit;
		BombWarning = Math.Max( 0, BombWarning - dt );
		AdvanceBolts( dt );
		Request();
		try { AdvanceFleet( dt ); }
		finally { receivers.Clear(); }
	}

	// Only scene membership can be shared during this synchronous pass.
	// Each pilot reads current positions, health, allegiances and occlusion.
	// Damage, retirement and new bodies invalidate even within one step.
	readonly List<IDamageable> receivers = new();
	List<IDamageable> Receivers()
	{
		if ( receivers.Count == 0 )
			foreach ( var receiver in Scene.GetAllComponents<IDamageable>() ) receivers.Add( receiver );
		return receivers;
	}

	void AdvanceFleet( float dt )
	{
		int guns = 0;
		foreach ( var s in slots )
		{
			if ( s.State == -2 ) continue;
			if ( s.State == -1 && (s.Death -= dt) <= 0 )
			{
				Burst( s.Body.WorldPosition, 1 );
				receivers.Clear();
				s.Body.Destroy();
				s.Body = null;
				s.Shape = null;
				s.Npc = null;
				s.State = -2;
				continue;
			}
			if ( s.Role == 2 ) guns++;
			if ( s.Friendly ) { s.Leader = -1; Roll(); }
			if ( !Chase ) Exclude( s );
			if ( s.Role is 16 or 32 ) Path( s, dt );
			else Flight( s, dt );
			s.Body.LocalPosition = s.Point * Unit;
			s.Body.LocalRotation = s.Rotation;
		}
		empty = guns == 0 ? empty + dt : 0;
		elapsed += dt;
	}

	void Request()
	{
		if ( Chase && !(empty > .2 || elapsed > 1) ) return;
		int mask = -1, wanted = 4;
		if ( Chase )
		{
			empty = elapsed = 0;
			if ( Roll() <= .75f ) { mask = 3; wanted = 1; }
			else { mask = 16; wanted = 2 + (mission.NextRandom() & 1); }
		}
		var direction = new Vector3( (Roll()*2-1)*500, (Roll()*2-1)*500, (Roll()*2-1)*100 );
		StartWave( origin + direction.Normal * 700, mask, wanted );
	}

	// 49B925. The first free slot narrows the mask for this request.
	void StartWave( Vector3 at, int mask, int wanted )
	{
		int first = -1, second = -1, n = 0;
		foreach ( var s in slots )
		{
			if ( n >= wanted || n >= 4 ) break;
			if ( s.State != -2 || (s.Role & mask) == 0 ) continue;
			mask = s.Role;
			if ( n == 0 ) first = s.Index;
			if ( n == 1 ) second = s.Index;
			s.Leader = n == 0 ? -1 : n == 3 ? second : first;
			s.Formation = new Vector3( n == 1 ? 20 : -20, -20, 20 );
			s.Point = n == 0 ? at : slots[s.Leader].Point + s.Formation;
			if ( mask == 16 )
			{
				int id = s.Index - 10;
				s.Cursor.Node = (node + 152) % 80;
				s.Phase = s.Swing = 0;
				s.Offset = Offsets[2*id];
				s.Ahead = Offsets[2*id+1];
				s.Weave = Weave[id];
			}
			Spawn( s, mask == 16 ? 4 : 2 );
			n++;
		}
	}

	void Spawn( Slot s, int hp )
	{
		receivers.Clear();
		s.State = 0;
		s.Generation = (s.Generation + 1) & 0xffff;
		s.Hp = hp;
		string name = s.Role switch { 1 => "TIE Fighter", 2 => "StarViper", 16 => "StarViper carrier", 32 => "Bomb", _ => "Escort" };
		var body = s.Body = new GameObject( false, $"{name} {s.Index}" ) { Parent = GameObject };
		body.LocalPosition = s.Point * Unit;
		body.LocalRotation = s.Rotation;
		var view = body.AddComponent<SkyWing>();
		view.Fleet = this;
		view.Index = s.Index;
		body.AddComponent<ModelRenderer>().Model = Near[s.Index];
		s.Shape = body.AddComponent<SphereCollider>();
		s.Shape.Radius = Unit * (s.Role == 32 ? 1 : 10);
		if ( Networking.IsHost && !s.Friendly && s.Role != 32 )
		{
			body.Tags.Add( "npc" );
			body.Tags.Add( s.Role == 1 ? "imperial" : "xizor" );
			s.Npc = body.AddComponent<SkyFighter>();
			s.Npc.DisplayName = name;
			s.Npc.View = view;
			s.Npc.MaxHealth = s.Npc.Health = hp;
		}
		else if ( Networking.IsHost ) body.AddComponent<SkyIntercept>().View = view;
		body.Enabled = true;
	}

	internal float Life( int index ) => slots != null ? slots[index].Hp : 0;
	internal void Hit( int index, in DamageInfo info )
	{
		if ( !Networking.IsHost || slots == null || !info.Attacker.IsValid() ) return;
		var s = slots[index];
		if ( s.State < 0 || info.Attacker.GetComponentInParent<SkyWing>().IsValid() ) return;
		s.Hp -= 1 + (mission.NextRandom() & 1);
		Impact( s, false );
		if ( s.Hp <= 0 ) Kill( s, false );
		else if ( s.Npc.IsValid() ) s.Npc.Health = s.Hp;
	}

	internal bool Proximity( Vector3 worldPoint, float radiusPc )
	{
		if ( !Networking.IsHost || slots == null ) return false;
		bool hit = false;
		foreach ( var s in slots )
		{
			if ( s.State < 0 || s.Body.WorldPosition.Distance( worldPoint ) >= radiusPc * Unit ) continue;
			hit = true;
			Kill( s, false );
		}
		return hit;
	}

	void Kill( Slot s, bool immediate )
	{
		if ( s.State < 0 || s.Role == 8 ) return;
		receivers.Clear();
		Impact( s, true );
		s.State = -1;
		s.Hp = 0;
		s.Target = null;
		s.Death = immediate || s.Role == 32 ? 0 : 1;
		s.Leader = -1;
		s.Spin = (5 + 2*Roll()) * (Roll() > .5f ? 1 : -1);
		s.Shape.Enabled = false;
		if ( s.Npc.IsValid() ) s.Npc.Health = 0;
		if ( Chase && s.Role is 1 or 2 or 16 && ++Kills % 25 == 0 ) Audio( 5, s.Body.WorldPosition, 1, 1 );
		Burst( s.Body.WorldPosition, 3 );
	}

	protected override void OnDestroy()
	{
		Engaged = false;
		if ( Networking.IsHost && motion.IsValid() ) motion.GameObject.Destroy();
		motion = null;
		receivers.Clear();
		slots = null;
		ship = null;
		mission = null;
		ReleaseEffects();
	}
}

public sealed class SkyFighter : MountedNpc, Component.IDamageable
{
	[Property] public SkyWing View { get; set; }
	internal override bool CombatReady => View.IsValid() && View.Fleet.IsValid() && View.Fleet.Engaged && Health > 0;
	protected override void OnStart()
	{
		if ( Networking.IsHost && !Scene.IsEditor ) RegisterActor( 0 );
	}
	void IDamageable.OnDamage( in DamageInfo info ) => View.Fleet.Hit( View.Index, info );
}

public sealed class SkyIntercept : Component, Component.IDamageable
{
	[Property] public SkyWing View { get; set; }
	public float MaxHealth => 2;
	public float Health => View.IsValid() && View.Fleet.IsValid() ? View.Fleet.Life( View.Index ) : 0;
	void IDamageable.OnDamage( in DamageInfo info ) => View.Fleet.Hit( View.Index, info );
}

public sealed class SkyWing : Component
{
	[Property] public SkyFighters Fleet { get; set; }
	[Property] public int Index { get; set; }
	ModelRenderer renderer;
	protected override void OnUpdate()
	{
		if ( !Scene.Camera.IsValid() || !Fleet.IsValid() ) return;
		renderer ??= GetComponent<ModelRenderer>();
		bool far = Scene.Camera.WorldPosition.Distance( WorldPosition ) > 200 * PcMeshes.Scale;
		var model = (far ? Fleet.Far : Fleet.Near)[Index];
		if ( renderer.Model != model ) renderer.Model = model;
	}
}
