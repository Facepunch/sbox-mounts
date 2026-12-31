using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// DATA25–27, 494800 state followed by 494A90 aim. All quantities below are PC units.
public sealed class CityGun : MountedNpc, Component.IDamageable
{
	const float Unit = PcMeshes.Scale;
	[Property] public int Dfob { get; set; }
	[Property] public int Bits { get; set; }
	[Property] public int InitialHealth { get; set; }
	[Property] public float Delay { get; set; }
	[Property] public float Height { get; set; }
	[Property] public Vector2 InitialAim { get; set; }
	[Property] public GameObject Barrel { get; set; }
	[Property] public GameObject Wreck { get; set; }
	[Property] public GameObject Spent { get; set; }
	[Property] public EchoEncounter Combat { get; set; }
	public int Phase { get; private set; } = 3;
	Vector2 Aim { get; set; }
	SewerScripts scripts;
	SuprosaMission freighter;
	bool polling, ready;
	float timer;
	int attempts;
	Component target;
	internal override bool CombatReady => ready && Phase != 4 && Combat.IsValid() && Combat.CombatPlayer.IsValid();
	public int Shots { get; private set; }
	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		Aim = InitialAim;
		if ( !Networking.IsHost ) return;
		scripts = GetComponentInParent<SewerScripts>();
		freighter = GetComponentInParent<SuprosaMission>();
		polling = (Bits & 0x400) != 0;
		Barrel.LocalRotation = Rotation.FromYaw( Aim.x ) * Rotation.FromRoll( Aim.y );
		timer = Delay;
		MaxHealth = HitPoints = InitialHealth;
		RegisterActor( Height * Unit );
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || Phase is 0 or 4 || !Combat.IsValid() ||
			!float.IsFinite( hit.Damage ) || hit.Damage <= 0 ) return;
		if ( hit.Attacker.IsValid() && (hit.Attacker.GetComponentInParent<CityGun>().IsValid() ||
			hit.Attacker.GetComponentInParent<EchoTripod>().IsValid()) ) return;
		Combat.HitEffect( hit );
		HitPoints = Math.Max( 0, (int)(HitPoints - hit.Damage) );
	}

	protected override void BeginPcDeath()
	{
		Phase = 4;
		Publish();
		target = null;
		ready = false;
		if ( Combat.IsValid() ) Combat.Play( EchoEncounter.Cue.TripodDeath, WorldPosition );
		ApplyDeath();
	}

	bool hidden;
	void ApplyDeath()
	{
		if ( hidden ) return;
		hidden = true;
		GetComponent<HullCollider>( true ).Enabled = false;
		foreach ( var child in GameObject.Children )
			if ( child != Wreck && child != Spent ) child.Enabled = false;
		if ( Wreck.IsValid() ) Wreck.Enabled = true;
		if ( Spent.IsValid() )
		{
			Spent.LocalRotation = Barrel.LocalRotation;
			Spent.Enabled = true;
		}
	}

	internal static float Wrap( float degrees )
	{
		while ( degrees > 180 ) degrees -= 360;
		while ( degrees < -180 ) degrees += 360;
		return degrees;
	}

	// 494CA8 converts the existing barrel matrix back to angles even while
	// stowing. Only the goal snaps to 180 at 494C6C.
	static float Turn( float current, float goal, float dt ) =>
		Wrap( current + Wrap( goal - current ) * (2 * dt) );

	static bool WithinArc( int bits, float yaw, float pitch ) =>
		((bits & 16) != 0 || yaw != 180) && Math.Abs( pitch ) < ((bits & 0x2000) != 0 ? 65 : 45);
	void State( float distance, float dt )
	{
		if ( polling )
		{
			timer -= dt;
			if ( timer > 0 ) return;
			polling = distance > 100;
			timer = polling ? 1 : 0;
			return;
		}
		if ( (Bits & 4) == 0 && distance >= 100 ) { polling = true; timer = 1; }
		timer -= dt;
		if ( timer > 0 ) return;
		switch ( Phase )
		{
			case 0:
				if ( distance < 100 ) { Phase = 2; timer = 2; }
				else { polling = true; timer = 1; }
				break;
			case 1: Phase = 0; timer = 1; break;
			case 2: Phase = 3; timer = 1 + Combat.Roll(); attempts = 0; break;
		}
	}

	void Publish()
	{
		if ( Combat.IsValid() && Combat.Motion.IsValid() )
			Combat.Motion.Record( Dfob, new Vector4( Aim.x, Aim.y, Phase, 0 ) );
	}

	protected override void OnFixedUpdate()
	{
		if ( Scene.IsEditor ) return;
		if ( !Networking.IsHost && Combat.IsValid() && Combat.Motion.IsValid() && Combat.Motion.Read( Dfob, out var sample ) )
		{
			Aim = new Vector2( sample.x, sample.y );
			Phase = (int)sample.z;
		}
		if ( Phase == 4 ) { ApplyDeath(); return; }
		if ( Networking.IsHost )
		{
			ready = Combat.IsValid() && Combat.CombatPlayer.IsValid() &&
				(freighter.IsValid() ? freighter.Linked( Dfob ) : scripts.IsValid() && scripts.Linked( Dfob ));
			if ( !ready ) { target = null; return; }
			State( WorldPosition.Distance( Combat.CombatPlayer.WorldPosition ) / Unit, Time.Delta );
			if ( polling || Phase == 0 ) { ready = false; target = null; return; }
			if ( Phase == 1 ) Aim = new Vector2( Turn( Aim.x, 180, Time.Delta ), Aim.y * (1 - 2 * Time.Delta) );
			else
			{
				// 4953C2..4953E6 adds height in world Z even for inverted
				// mounts. All placed city barrel translations are zero.
				var eye = WorldPosition + Vector3.Up * (Height * Unit);
				if ( timer <= 0 || !ImperialTargets.Hostile( target, this ) )
					target = ImperialTargets.Nearest( this, eye, Vector3.Zero, -1, 10000 * Unit * Unit, true );
				if ( !target.IsValid() )
				{
					if ( ImperialTargets.IgnorePlayers ) return;
					target = Combat.CombatPlayer;
				}
				var point = target is PlayerController || target.GetComponent<PlayerController>().IsValid()
					? target.WorldPosition + Vector3.Up * (4 * Unit) : ImperialTargets.Center( target );
				AimAt( eye, point );
			}
			Publish();
		}
		Barrel.LocalRotation = Rotation.FromYaw( Aim.x ) * Rotation.FromRoll( Aim.y );
	}

	void AimAt( Vector3 eye, Vector3 point )
	{
		var delta = point - eye;
		var dir = WorldRotation.Inverse * delta.Normal;
		float yaw = MathF.Atan2( -dir.x, dir.y ) * 180 / MathF.PI;
		float pitch = (Bits & 8) != 0 ? MathF.Asin( Math.Clamp( dir.z, -1, 1 ) ) * 180 / MathF.PI : 0;
		bool side = (Bits & 16) != 0;
		if ( side ) yaw = Math.Abs( yaw ) > 90 ? 180 : yaw + (yaw > 0 ? 90 : -90);
		Aim = new Vector2( Turn( Aim.x, yaw, Time.Delta ), Aim.y + (pitch - Aim.y) * (2 * Time.Delta) );
		if ( Phase != 3 || timer >= 0 ) return;
		Aim += new Vector2( Combat.Roll() - .5f, Combat.Roll() - .5f ) * 5;
		if ( WithinArc( Bits, yaw, pitch ) && Combat.PatrolRange( point - WorldPosition ) )
		{
			var rot = WorldRotation * Rotation.FromYaw( Aim.x ) * Rotation.FromRoll( Aim.y );
			if ( side ) rot *= Rotation.FromYaw( yaw > 0 ? -90 : 90 );
			var muzzle = WorldPosition + rot.Up * ((Height + ((Bits & 0x40) != 0 ? attempts * .5f - .5f : 0)) * Unit);
			// At 495025 arg 1 is the elevated target (stack +58 before
			// pushes), arg 2 the advanced muzzle (+4C). 401000 uses the
			// original muzzle. Test intervening cover all the way to target.
			var hit = Scene.Trace.Ray( muzzle + rot.Left * (1.5f * Unit), point ).IgnoreGameObjectHierarchy( GameObject ).Run();
			if ( !hit.StartedSolid && (!hit.Hit || ImperialTargets.BelongsTo( hit.GameObject, target )) )
			{
				Combat.Fire( GameObject, muzzle, rot.Left, 325, 8, 22.5f, 5, EchoEncounter.ShotKind.Train );
				// 4950F6 consumes one roll and 46F8FF cancels the quarter rate.
				Combat.PatrolSound( 53, WorldPosition, .7f + .6f * Combat.Roll(), 25000 );
				Shots++;
			}
		}
		// A failed trace, distance or angle still consumes this attempt.
		if ( (Bits & 4) == 0 ) timer = 1 + Combat.Roll();
		else if ( ++attempts < 3 && (Bits & 0x40) != 0 ) timer = .2f;
		else { Phase = 1; timer = 1.2f; }
	}

	protected override void OnDestroy()
	{
		target = null;
		scripts = null;
		freighter = null;
		base.OnDestroy();
	}
}
