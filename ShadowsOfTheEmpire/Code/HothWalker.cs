using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

public sealed class HothZone : MountedNpc, Component.IDamageable
{
	internal HothWalker Owner;
	internal override bool CombatReady => Owner.IsValid() && Owner.Ready;
	internal bool Head;
	public new float Health => Owner.IsValid() ? Owner.Health : 0;
	protected override void OnStart()
	{
		MaxHealth = VehicleCombat.AtAtHealth;
		if ( Networking.IsHost && Head && Owner.IsValid() ) RegisterActor( GetComponent<HullCollider>().Center.z );
	}
	void IDamageable.OnDamage( in DamageInfo info )
	{
		if ( Owner.IsValid() && info.Attacker != Owner.GameObject ) Owner.Hit( info, Head, GetComponent<HullCollider>() );
	}
}

public sealed class HothWalker : Component
{
	HothMission mission;
	int generation, slot;
	internal bool Ready => generation == 0 || mission.IsValid() && mission.Engaged && mission.Battle?.Generation == generation;

	internal void CableTrip( HothMission owner )
	{
		if ( mission.IsValid() && mission == owner ) mission.Battle?.CableTrip( generation, slot );
	}

	internal void BindWave( HothMission owner, int index )
	{
		mission = owner;
		slot = index;
		generation = owner.Battle.Generation;
	}

	[Property] public bool Standalone { get; set; }
	internal WalkerOrders Orders { get; private set; }
	internal Vector3 HeadOffset => zones[4].LocalPosition;
	internal HothZone HeadZone => zones?[4].GetComponent<HothZone>();
	public Component Target { get; private set; }
	public HothBlasters Blasters { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; private set; } = VehicleCombat.AtAtHealth;
	public int Shots { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Frame { get; private set; }
	public bool Fallen => Health <= 0 && Frame >= 29;
	public bool Walking => steps?.IsPlaying == true;
	const float S = PcMeshes.Scale;
	const float WalkRate = 9;
	// Mean rearward foot displacement per planted interval. See vehicle-work/ATAT.md.
	internal const float Travel = WalkRate * (17.42f + 20.39f + 31.11f + 28.79f) / (18 + 22 + 21 + 22);
	static readonly float[] Delays = [0.2f,0.1f,0.3f,0.25f,0.4f,0.1f,0.2f,0.32f,0.15f];
	LevelData.HothRig rig;
	HothNpc source;
	GameObject[] bones, zones;
	WalkerTowTarget cable;
	SoundEvent cannon, crash, tread;
	SoundHandle steps;
	[Sync( SyncFlags.FromHost )] Vector3 aim { get; set; }
	[Sync( SyncFlags.FromHost )] float volley { get; set; } = -1;
	int sequence, scan;
	NpcClock scanClock;
	bool shortScan;
	bool second;
	float reload, elapsed;
	Vector3 Ahead => WorldRotation * Vector3.Left;

	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		source = HothNpc.Current();
		rig = source?.Rig;
		var assets = SpeederAssets.Current();
		if ( rig == null || assets == null ) { if ( Networking.IsHost ) GameObject.Destroy(); return; }
		// Only the mounted prefab has a static renderer for the menu.
		if ( GetComponent<ModelRenderer>( true ) is {} preview ) preview.Enabled = false;
		GameObject.Tags.Add( "npc" );
		GameObject.Tags.Add( "sote_imperial" );
		bones = new GameObject[rig.Bones.Length];
		for ( int i = 0; i < bones.Length; ++i )
		{
			var b = rig.Bones[i];
			var joint = bones[i] = new GameObject( true, $"AT-AT joint {i+109}" );
			joint.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			joint.Parent = b.Parent < 0 ? GameObject : bones[b.Parent];
			joint.LocalScale = Vector3.One * b.Scale;
			if ( b.Model != null ) joint.AddComponent<ModelRenderer>().Model = b.Model;
		}
		zones = new GameObject[rig.Zones.Length];
		for ( int i = 0; i < zones.Length; ++i )
		{
			var z = rig.Zones[i];
			var obj = zones[i] = new GameObject( true, $"AT-AT zone {i}" ) { Parent = GameObject };
			obj.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			obj.LocalPosition = z.Base * S;
			obj.LocalRotation = Rotation.Identity;
			var receiver = obj.AddComponent<HothZone>();
			receiver.Owner = this;
			receiver.Head = i == 4;
			var hull = obj.AddComponent<HullCollider>( false );
			hull.Type = HullCollider.PrimitiveType.Cylinder;
			hull.Radius = z.Radius * S;
			hull.Height = z.Height * S;
			hull.Center = Vector3.Up * (hull.Height / 2);
			hull.Enabled = true;
		}
		bones[24].Enabled = false;
		if ( !Networking.IsHost ) return;
		BindWeapons( assets );
		aim = Ahead;
		Pose();
		if ( Standalone ) Orders = new WalkerOrders( this, rig.Zones );
	}

	internal void Resume( HothMission owner, int index )
	{
		BindWave( owner, index );
		BindWeapons( SpeederAssets.Current() );
	}

	void BindWeapons( SpeederAssets assets )
	{
		Blasters = assets.BlastersFor( Scene );
		cable = GetComponent<WalkerTowTarget>();
		cable.Trip += Collapse;
		cannon = Snowspeeder.SoundFor( "wlkbst03" );
		crash = Snowspeeder.SoundFor( "ex-lrg1" );
		tread = Snowspeeder.SoundFor( "atat_2" );
		ResetScan();
	}

	BlastCredit blast;
	// Carry fractional loss across synchronized float writes (625 body hits).
	double roundoff;
	internal void Hit( in DamageInfo hit, bool head, HullCollider hull )
	{
		float damage = hit.Damage;
		if ( !Networking.IsHost || Health <= 0 || !float.IsFinite( damage ) || damage < 0 ) return;
		double loss = ArmorSource.Rocket( hit, hull, head ? 40 : 8, ref blast, out float rocket )
			? rocket : VehicleCombat.HeavyLoss( damage, head, hit.Tags.Has( ArmorSource.Flight ) );
		if ( loss <= 0 ) return;
		double remaining = Health + roundoff - loss;
		Health = remaining < 1e-8 ? 0 : (float)remaining;
		roundoff = remaining - Health;
		NpcFx.VehicleHit( this, hit, Health == 0 );
		Orders?.Attacked( hit.Attacker );
		BossHud.Hit( this, hit );
		if ( Health == 0 ) cable.KnockDown();
	}

	void ResetScan()
	{
		scan = (int)((1 + 2 * Game.Random.Float()) * (shortScan ? 20 : 30));
	}

	bool wrecked;
	void Wreck()
	{
		wrecked = true;
		// PC state 8 replaces the falling shields with five short volumes.
		for ( int i = 0; i < 5; i++ )
		{
			var (x,y,h) = i switch
			{
				0 => (-5,-20,10), 1 => (0,5,20), 2 => (10,40,50),
				3 => (15,75,40), _ => (15,105,5)
			};
			var z = zones[i];
			z.LocalPosition = new Vector3( x,y,0 ) * S;
			var hull = z.GetComponent<HullCollider>();
			hull.Enabled = false;
			hull.Radius = 10 * S;
			hull.Height = h * S;
			hull.Center = Vector3.Up * (hull.Height / 2);
			hull.Enabled = true;
		}
		if ( crash != null ) Sound.Play( crash, WorldPosition ).Pitch = 0.0625f;
	}

	NpcFx.Sequence debris;
	NpcClock collapseClock;
	void Collapse()
	{
		Orders?.Clear();
		Orders = null;
		Health = Frame = 0;
		debris = new NpcFx.Sequence( true );
		Target = null;
		steps?.Stop();
		steps = null;
		zones[5].Enabled = false;
		bones[0].Enabled = false;
		bones[24].Enabled = true;
		if ( crash != null ) Sound.Play( crash, WorldPosition ).Pitch = 0.0625f;
		Pose();
	}

	void Pose()
	{
		bool dead = Health <= 0;
		int f = (int)Frame;
		float t = Frame - f;
		for ( int i = dead ? 6 : 0; i < (dead ? 30 : 24); ++i )
		{
			var keys = dead ? rig.Bones[i].Fall : rig.Bones[i].Walk;
			var a = keys[f];
			var b = keys[Math.Min(29,f+1)];
			var pos = a.Position + (b.Position - a.Position) * t;
			if ( i == 0 ) pos.y = 33.5f;
			if ( i is 2 or 3 && volley >= 0 )
			{
				float time = volley - (i == 2 ? 0 : 0.1f);
				pos.y = 16.11f - 25 * Math.Max( 0, Math.Min( time, 0.4f - time ) );
			}
			bones[i].LocalPosition = pos * S;
			bones[i].LocalRotation = LevelData.Rig.Rotate( LevelData.Rig.BlendAngles( a.Angles, b.Angles, t ) );
		}
		if ( dead )
		{
			float k = Math.Min( 1, elapsed * 0.25f );
			for ( int i = 0; i < 5; ++i )
			{
				var offset = i < 2 ? new Vector3( 0, 20*k, -60*k ) :
					i < 4 ? new Vector3( 10*k, 60*k, -50*k ) : new Vector3( 10*k, 55+65*k, -70*k );
				var z = rig.Zones[i].Base;
				zones[i].LocalPosition = ((i == 4 ? Vector3.Up * z.z : z) + offset) * S;
			}
			return;
		}
		bones[0].WorldRotation = Rotation.LookAt( aim ) * Rotation.FromYaw( -90 );
		var angles = Rotation.LookAt( WorldRotation.Inverse * aim ).Angles();
		float yaw = (angles.yaw - 90 + 540) % 360 - 180;
		zones[4].LocalPosition = new Vector3( -yaw * 0.25f, 55 - Math.Abs(yaw)/6, 72 - angles.pitch/3 ) * S;
	}

	void Fire( float side )
	{
		var neck = bones[0];
		var muzzle = neck.WorldPosition + neck.WorldRotation * new Vector3( side,33.5f,-6.75f ) * S;
		var axis = aim;
		if ( Orders != null && !Orders.Aim( neck.WorldPosition, muzzle, aim, out axis ) ) return;
		float spread = Orders?.Large == true ? .4f : 2;
		var direction = Rotation.FromYaw( Game.Random.Float(-spread,spread) ) * Rotation.LookAt( axis )
			* Rotation.FromPitch( Game.Random.Float(-spread,spread) );
		Blasters.Fire( GameObject, muzzle, direction, 1.5f, VehicleCombat.AtAtBolt, 30 );
		NpcFx.Muzzle( this, muzzle, 1, .2f, true );
		if ( cannon != null ) Sound.Play( cannon, muzzle ).Pitch = 0.125f;
		Shots++;
	}

	// Refresh only the immutable resources. Keep the original joints, combat,
	// collision, cable subscription and state of a fallen walker.
	void RefreshAssets()
	{
		var next = HothNpc.Current();
		var assets = SpeederAssets.Current();
		if ( next?.Rig == null || assets == null ) return;
		source = next;
		rig = next.Rig;
		Orders?.Rebind( rig.Zones );
		for ( int i = 0; i < bones.Length; i++ )
		{
			var b = rig.Bones[i];
			bones[i].LocalScale = Vector3.One * b.Scale;
			if ( bones[i].GetComponent<ModelRenderer>( true ) is {} visual ) visual.Model = b.Model;
		}
		if ( !Networking.IsHost ) return;
		if ( Blasters.IsValid() ) Blasters.Release();
		Blasters = assets.BlastersFor( Scene );
		cannon = Snowspeeder.SoundFor( "wlkbst03" );
		crash = Snowspeeder.SoundFor( "ex-lrg1" );
		steps?.Stop();
		steps = null;
		tread = Snowspeeder.SoundFor( "atat_2" );
	}

	protected override void OnUpdate()
	{
		if ( rig == null ) return;
		if ( !Networking.IsHost )
		{
			if ( source?.Rig == null ) RefreshAssets();
			if ( wrecked || (Health > 0 && aim.LengthSquared == 0) ) return;
			zones[5].Enabled = bones[0].Enabled = Health > 0;
			bones[24].Enabled = Health <= 0;
			// Collapse uses Frame = min(29, elapsed * 5). Zone travel
			// saturates at four seconds, before the last animation frame.
			if ( Health <= 0 ) elapsed = Frame / 5;
			Pose();
			if ( Fallen ) Wreck();
			return;
		}
		if ( source?.Rig == null || !Blasters.IsValid() || Blasters.Source?.Beam == null ) RefreshAssets();
		if ( !Blasters.IsValid() ) return;
		float dt = Time.Delta;
		if ( Health <= 0 && (!Fallen || debris != null) )
		{
			for ( int count = collapseClock.Steps( dt ); count > 0; --count )
			{
				if ( !Fallen && Game.Random.Int( 0, 15 ) == 0 )
				{
					var point = WorldPosition + Ahead * (50 * S) + NpcFx.Scatter( 50, 25 ) + Vector3.Up * (25 * S);
					NpcFx.Emit( this, point, Game.Random.Float( 4, 12 ), 0, hoth: true );
					NpcFx.SoundAt( this, 29, point, Game.Random.Float( .25f, .75f ), 24000 );
				}
				if ( debris?.Advance( this, bones[24].WorldPosition ) == false ) debris = null;
			}
		}
		if ( Fallen ) return;
		if ( Health <= 0 )
		{
			elapsed += dt;
			Frame = Math.Min( 29, elapsed * 5 );
			Pose();
			if ( Fallen )
			{
				Wreck();
				// 450D52 tests the next animation sample before entering state 8.
				if ( mission.IsValid() ) mission.Battle?.Retire( generation, HothUnit.Walker, slot );
			}
			return;
		}
		Advance( dt );
	}

	internal void Advance( float dt )
	{
		if ( Health <= 0 ) return;
		if ( !Ready )
		{
			if ( Target != null || volley >= 0 ) LoseTarget();
			steps?.Stop();
			steps = null;
			if ( mission.IsValid() && mission.Presenting( generation ) )
			{
				// DATA03 wake clears translation speed, independently of the walking clip.
				Frame = WalkerGait.Step( Frame, dt * WalkRate, 29, false );
				Pose();
			}
			return;
		}
		int stepDirection = 1;
		if ( Standalone ) Orders ??= new WalkerOrders( this, rig.Zones );
		if ( Orders != null )
		{
			Orders.Think( bones[0].WorldPosition, dt, cable.Tethered );
			stepDirection = Orders.Advance( Travel * S * dt );
			if ( Target != Orders.Enemy )
			{
				LoseTarget();
				Target = Orders.Enemy;
			}
		}
		// 44FE79 clears +1C8 on the mission wake. Only the range
		// and standalone orders use the approved planted-foot travel.
		else if ( generation == 0 ) WorldPosition += Ahead * (Travel * S * dt);
		float gait = stepDirection != 0 ? 1 : Orders?.PivotRate ?? 0;
		if ( steps == null && tread != null )
		{
			steps = Sound.Play( tread, WorldPosition );
			steps.Pitch = 0.25f;
		}
		if ( steps != null ) steps.Position = WorldPosition;
		if ( gait > 0 ) Frame = WalkerGait.Step( Frame, dt * WalkRate * gait, 29, stepDirection < 0 );
		var origin = bones[0].WorldPosition;
		if ( Target != null && !ImperialTargets.Hostile( Target, this ) ) LoseTarget();
		int scans = Orders == null ? scanClock.Steps( dt ) : 0;
		while ( scans-- > 0 && !Target.IsValid() )
		{
			if ( --scan == 0 )
			{
				shortScan = !shortScan;
				ResetScan();
			}
			else if ( (scan & 7) == 0 )
				Target = ImperialTargets.Nearest( this, origin, Ahead, 0.5f, 1000*S * (1000*S), false,
					receivers: mission?.Candidates() );
		}
		var diff = Target.IsValid() ? ((Orders?.Point ?? ImperialTargets.Center( Target )) - origin) / S : Vector3.Zero;
		bool inArc = Target.IsValid() && diff.Length <= 1000 && Ahead.Dot( diff.Normal ) >= .5f;
		if ( Orders == null && Target.IsValid() && !inArc ) LoseTarget();
		var goal = inArc ? diff.Normal : Ahead;
		if ( inArc && Orders?.Large == true ) goal = (Orders.TrackingPoint( origin ) - origin).Normal;
		var right = new Vector3( aim.y, -aim.x, 0 ).Normal;
		var correction = Vector3.Cross( right, aim ) * Math.Clamp( goal.z - aim.z,-2,4 )
			- right * Vector3.Cross( aim, goal ).z;
		aim = (aim + correction * (2 * Math.Min(dt,0.1f))).Normal;
		Pose();
		if ( volley >= 0 )
		{
			volley += dt;
			if ( !second && volley >= 0.1f )
			{
				if ( Orders == null || (inArc && diff.Length <= 950) ) Fire(-3.8f);
				second = true;
			}
			if ( volley >= 1 ) volley = -1;
		}
		else if ( inArc && (reload -= dt) <= 0 && (Orders == null || aim.Dot( goal ) > .995f) )
		{
			sequence = (sequence+1) % Delays.Length;
			reload = Delays[sequence];
			if ( diff.Length <= 950 )
			{
				volley = 0;
				second = false;
				Fire(3.8f);
			}
		}
	}

	protected override void OnDisabled()
	{
		steps?.Stop();
		steps = null;
		if ( !Standalone ) return;
		Orders?.Clear();
		Target = null;
	}

	void LoseTarget()
	{
		Target = null;
		shortScan = second = false;
		volley = -1;
		ResetScan();
	}

	protected override void OnDestroy()
	{
		Orders?.Clear();
		Orders = null;
		Target = null;
		if ( cable.IsValid() ) cable.Trip -= Collapse;
		steps?.Stop();
		steps = null;
		if ( Blasters.IsValid() ) Blasters.Release();
		Blasters = null;
		source = null;
		rig = null;
		bones = zones = null;
		mission = null;
	}
}
