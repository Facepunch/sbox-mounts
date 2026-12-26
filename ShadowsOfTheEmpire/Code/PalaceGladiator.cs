using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// Counters at 58C are PC updates. The reveal and attack gates count seconds.
internal struct GladiatorState
{
	internal int Phase, State, Counter;
	internal float Reveal, Cooldown, Pending, Hp;
	internal bool Active => State is 0 or 5 or 7 or 8 && Hp >= 1;
	internal bool Shield( int zone ) => zone switch
	{
		-1 or 8 => Phase < 3, 1 or 2 or 3 => Phase < 2, 6 or 7 => Phase == 0, _ => false
	};
	internal bool Queue( int zone, float amount )
	{
		if ( !Active || !Shield( zone ) || !float.IsFinite( amount ) || amount <= 0 ) return false;
		// 4634D7 Jedi, 46371F EShd, 463B4A maximum pending hit.
		Pending = Math.Max( Pending, amount * .5f * (zone switch { 1 => .6f, 8 or -1 => 1, _ => .3f }) );
		return true;
	}
	internal bool Flush()
	{
		if ( Pending <= 0 ) return false;
		Hp -= Math.Min( 4.5f, Pending );
		Pending = 0;
		if ( Hp >= 1 ) return false;
		Hp = 0;
		State = 11;
		Counter = Phase == 0 ? 120 : 60;
		Reveal = Phase == 0 ? 4 : 0;
		return true;
	}
	internal void BeginReveal()
	{
		State = 10;
		Counter = 60;
		if ( Phase < 3 ) Hp = 1000;
		Reveal = Phase == 0 ? 16 : Phase < 3 ? 6 : 0;
		Cooldown = Phase switch { 1 => 10, 2 => 9, _ => 0 };
	}
	internal int Advance( float dt, bool clipEnd )
	{
		if ( Cooldown > 0 ) Cooldown -= dt;
		if ( Reveal > 0 ) Reveal -= dt;
		switch ( State )
		{
			case 10:
				if ( Phase == 3 )
				{
					if ( --Counter <= 0 ) return State = 4;
				}
				else if ( Reveal <= 0 ) return State = 0;
				break;
			case 11:
				if ( --Counter <= 0 || clipEnd ) { Counter = 60; return State = 3; }
				break;
			case 3:
				if ( Phase == 0 ? Reveal <= 0 : --Counter <= 0 )
				{
					++Phase;
					BeginReveal();
					return 10;
				}
				break;
		}
		return -1;
	}
}

public sealed partial class PalaceGladiator : MountedNpc, Component.IDamageable, ISupportRadio
{
	const float Unit = PcMeshes.Scale, Dt = .02f;
	[Property] public EchoEncounter Encounter { get; set; }
	[Property] public GameObject Body { get; set; }
	[Property] public GameObject Pelvis { get; set; }
	[Property] public GameObject Torso { get; set; }
	[Property] public GameObject[] Joints { get; set; }
	[Property] public GameObject[] Zones { get; set; }
	[Sync( SyncFlags.FromHost )] public float DisplayHealth { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Phase { get; private set; } = -1;
	[Sync( SyncFlags.FromHost )] public int Motion { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Frame { get; private set; }
	GladiatorState ai = new() { State = 1 };
	NpcClock clock;
	Component victim;
	float age, heightTime, elapsed, fade, fadeDuration, impactDelay;
	readonly Rotation[] previous = new Rotation[15];
	readonly Vector3[] previousPosition = new Vector3[15];
	int shown = -1;
	[Property] public bool Standalone { get; set; }
	MenuActorBank menu;
	MenuPursuit pursuit;
	SupportRadio radio;
	bool joined;
	float ground, headLift;
	LevelData.GladiatorData Data => Standalone ? menu?.Gladiator : FootLevel.Gladiator;
	float ISupportRadio.RadioRange => Standalone && CombatReady ? 1800 : 0;
	void ISupportRadio.ReceiveReport( GroundContact report ) => radio.Receive( this, report );
	internal override bool CombatReady => ai.Active && Encounter.IsValid() && (Standalone || EchoEncounter.Living( Encounter.CombatPlayer ));
	SewerScripts Scripts => Standalone ? null : GetComponentInParent<SewerScripts>();
	float Roll() => Encounter.Roll();

	protected override void OnStart()
	{
		if ( !Standalone || !MountedNpc.IsGameplay( Scene ) ) return;
		menu = MenuActorBank.Current( "gladiator_droid" );
		if ( !Networking.IsHost ) return;
		if ( Data == null ) { GameObject.Destroy(); return; }
		Encounter = EchoEncounter.Join( this, TroopBank.Current() );
		if ( !Encounter.IsValid() ) { GameObject.Destroy(); return; }
		joined = true;
		Encounter.MenuBosses++;
		// The spawner offsets the unposed rig by its local preview bounds.
		// Anchor the PC height wave to the actual supporting floor.
		var floor = Scene.Trace.Ray( WorldPosition + Vector3.Up * Unit, WorldPosition - Vector3.Up * (24*Unit) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "npc", "player" ).Run();
		ground = floor.Hit && !floor.StartedSolid ? floor.EndPosition.z : WorldPosition.z;
		WorldPosition = WorldPosition.WithZ( ground );
		Activate();
		Play( 1 );
		Pose();
	}
	internal void Activate()
	{
		if ( !Networking.IsHost || Scene.IsEditor || ai.State != 1 || !Encounter.IsValid() || Data == null ) return;
		ai.BeginReveal();
		MaxHealth = 1000;
		Reveal();
		RegisterActor( 20 * Unit );
		if ( !Standalone ) GetComponentInParent<CityMusic>()?.Boss();
	}

	void Reveal()
	{
		Phase = ai.Phase;
		DisplayHealth = ai.Hp;
		if ( Phase < 3 ) HitPoints = ai.Hp;
		heightTime = 0;
		if ( Phase == 1 )
		{
			var offset = LocalRotation.Left * (21.32559967f * Unit);
			if ( Standalone ) pursuit.Advance( this, offset, 5*Unit, 12*Unit, ref ground, null, default );
			else LocalPosition += offset;
			Play( 5 );
			for ( int i = 0; i < 5; ++i ) Cue( "crunch1", WorldPosition );
		}
		if ( Phase == 2 ) { Play( 2 ); nextNode = -1; }
		if ( Phase == 3 )
			for ( int i = 0; i < 4; ++i ) Cue( "disruptr", WorldPosition );
		Show();
	}

	void Show()
	{
		if ( Phase == shown ) return;
		shown = Phase;
		Body.Enabled = Phase is >= 0 and < 3;
		Joints[2].Enabled = Joints[5].Enabled = Phase == 0;
		Pelvis.Enabled = Torso.Enabled = Joints[9].Enabled = Joints[11].Enabled = Phase < 2;
		if ( !Networking.IsHost )
		{
			if ( Standalone ) return;
			ai.Phase = Phase;
		}
		for ( int i = 0; i < Zones.Length; ++i )
			if ( Zones[i].IsValid() ) Zones[i].Enabled = ai.Shield( i );
	}

	void IDamageable.OnDamage( in DamageInfo hit ) => Shot( -1, hit );
	internal void Shot( int index, in DamageInfo hit )
	{
		if ( !Networking.IsHost || !Encounter.IsValid() || hit.Attacker == GameObject ||
			!ai.Queue( index, hit.Damage ) ) return;
		Encounter.HitEffect( hit );
		BossHud.Hit( this, hit );
		if ( Phase > 0 && ai.State != 5 && CombatReady && victim.IsValid() && !ImperialTargets.Ignored( victim ) ) Attack( 5 );
	}

	protected override void OnDeath( IDamageable.DeathEvent death ) { }

	protected override void OnUpdate()
	{
		// DATA27 Dfob 41. Restore only the host result, never replay Reveal.
		if ( !Standalone && !Networking.IsHost && Encounter.IsValid() && Encounter.Motion.IsValid() &&
			Encounter.Motion.Read( 41, out var sample, GameObject ) )
		{
			Phase = (int)sample.x;
			Motion = (int)sample.y;
			Frame = sample.z;
			DisplayHealth = sample.w;
		}
		if ( Standalone && Phase >= 0 && menu?.Gladiator == null ) menu = MenuActorBank.Current( "gladiator_droid" );
		if ( Scene.IsEditor || Phase < 0 || (!Standalone && !Encounter.IsValid()) || Data == null ) return;
		if ( Networking.IsHost )
		{
			base.OnUpdate();
			for ( int i = clock.Steps( Time.Delta ); i > 0 && ai.State != 4; --i ) TickBoss();
			if ( !Standalone && Encounter.Motion.IsValid() )
				Encounter.Motion.Record( 41, new Vector4( Phase, Motion, Frame, DisplayHealth ), LocalTransform );
		}
		else { Show(); Pose(); }
	}

	void TickBoss()
	{
		age += Dt;
		impactDelay -= Dt;
		if ( ai.Pending > 0 )
		{
			if ( ai.Flush() )
			{
				victim = null;
				StopLoops();
				if ( Phase == 0 ) Play( 4 );
			}
			DisplayHealth = ai.Hp;
			// BaseNpc.Kill is synchronous. Only the terminal phase kills
			// the sensing owner. A broken form still runs its death sequence.
			HitPoints = Math.Max( 1, ai.Hp );
			if ( impactDelay <= 0 ) { Cue( "ex-tiny1", WorldPosition ); impactDelay = .2f; }
		}
		switch ( ai.Advance( Dt, EndOfClip ) )
		{
			case 0:
				if ( Phase == 1 ) Scripts?.PhaseMort( 41 );
				Move();
				break;
			case 3:
				if ( Phase == 0 ) Cue( "crunch3", WorldPosition );
				Cue( "ex-med1", WorldPosition );
				break;
			case 10:
				Reveal();
				if ( Phase == 2 ) { Scripts?.XJet(); Scripts?.PhaseMort( 41 ); }
				break;
			case 4:
				Cue( "ex-lrg1", WorldPosition );
				HitPoints = 0;
				Scripts?.PhaseMort( 41 );
				Scripts?.Complete();
				if ( Standalone ) GameObject.Destroy();
				return;
			default:
				if ( CombatReady ) Decide();
				else { victim = null; StopLoops(); }
				break;
		}
		Animate();
		if ( Phase < 3 )
		{
			heightTime = Math.Min( 1, heightTime + Dt * (Phase == 1 ? 1f / 60 : .05f) );
			float wave = heightTime * MathF.Sin( age * MathF.PI / 2 );
			float z = Phase switch
			{
				1 => 123 - 8 * heightTime + (ai.Reveal > 0 ? 2.5f : 0) + wave,
				2 => 115 - 13 * heightTime + 3 * wave, _ => 123
			};
			if ( Standalone && Phase == 2 )
			{
				// The arena root descends 21 PC units and bobs another 3.
				// EShd 8 is only 20 above the root. Fit that descent to
				// the local floor while retaining the full oscillation.
				if ( headLift == 0 )
				{
					var head = Zones[8];
					var hull = head.GetComponent<HullCollider>();
					float bottom = head.LocalPosition.z + hull.Center.z - hull.Height * .5f;
					// One engine unit clears the mesh lip below the hit cylinder.
					headLift = Math.Max( 0, 24 + (1 - bottom) / Unit );
				}
				z += headLift * heightTime;
			}
			LocalPosition = LocalPosition.WithZ( Standalone ? ground + (z - 123) * Unit : z * Unit );
		}
	}

	// 4068B0, 406970. Row 6 reuses GDUP with a different blend.
	float Rate => Motion switch { 4 => 15, 5 => 7, _ => 10 };
	bool EndOfClip => Motion > 0 && Frame + Dt * Rate >= Data.Clips[Motion].Frames;
	void Play( int id, bool force = false )
	{
		if ( Motion == id && !force ) { elapsed = 0; return; }
		if ( Motion == 4 && elapsed < 2 || Motion == 5 && elapsed < 4 ) return;
		for ( int i = 0; i < 15; ++i )
		{
			previous[i] = Joints[i].LocalRotation;
			previousPosition[i] = Joints[i].LocalPosition;
		}
		fade = fadeDuration = id switch { 4 => .5f, 5 => .1f, 6 => 1, _ => .01f };
		elapsed = 0;
		if ( id != Motion ) Frame = 1;
		Motion = id;
	}
	void Animate()
	{
		if ( Motion == 0 ) return;
		elapsed += Dt;
		if ( Motion == 5 && elapsed > 4 ) Play( 6, true );
		if ( Motion == 1 && elapsed > 1 ) Play( 1, true );
		int last = Data.Clips[Motion].Frames;
		Frame += Dt * Rate;
		if ( Frame > last ) Frame = Motion == 1 ? Frame - last + 1 : last;
		fade -= Dt;
		Pose();
	}
	void Pose()
	{
		if ( Motion <= 0 || Phase >= 3 ) return;
		var clip = Data.Clips[Motion];
		float sample = Math.Clamp( Frame - 1, 0, clip.Frames - 1 );
		for ( int i = 0; i < 15; ++i )
		{
			var offsets = clip.Offsets[i];
			var pos = offsets.Length == 1 ? offsets[0] : LevelData.Rig.Blend( offsets, sample );
			var rot = LevelData.Rig.Rotate( LevelData.Rig.BlendAngles( clip.Angles[i], sample ) );
			Joints[i].LocalPosition = fade > 0 ? Vector3.Lerp( pos, previousPosition[i], fade / fadeDuration ) : pos;
			Joints[i].LocalRotation = fade > 0 ? Rotation.Slerp( rot, previous[i], fade / fadeDuration ) : rot;
		}
	}
	protected override void OnDisabled()
	{
		victim = null;
		StopLoops();
		base.OnDisabled();
	}
	protected override void OnDestroy()
	{
		StopLoops();
		base.OnDestroy();
		victim = null;
		if ( joined && Encounter.IsValid() ) Encounter.MenuBosses--;
		pursuit = default;
		radio = default;
		menu = null;
		Joints = Zones = null;
		Body = Torso = Pelvis = null;
		Encounter = null;
	}
}

public sealed class PalaceGladiatorZone : Component, Component.IDamageable
{
	[Property] public PalaceGladiator Boss { get; set; }
	[Property] public int Index { get; set; }
	public float Health => Boss.IsValid() ? Boss.DisplayHealth : 0;
	public float MaxHealth => 1000;
	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( Boss.IsValid() ) Boss.Shot( Index, hit );
	}
}
