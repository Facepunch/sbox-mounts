namespace IWEngine.WorldAtWar;

enum BarrelState { Whole, Burning, Burst }

/// <summary>A red barrel, by the rules of the original: any shot sets it on fire, and it blows up after a while, or at once if it gets enough.</summary>
[Hide]
public sealed class Barrel : Component, Component.IDamageable, IBlastTarget
{
	const string Explode = "destructibles/fx_barrelExp", Ignite = "destructibles/fx_barrel_ignite", Flames = "destructibles/fx_barrel_fire_top";
	const float Strength = 150, FuseTime = 1.05f, FuseLeast = 10, FuseMost = 20;
	const float Radius = 250, MostDamage = 250, LeastDamage = 1, BlastHeight = 30;
	const float HalfHeight = 22, Top = 44, ChainTime = 1;

	internal BarrelPlan Plan { get; set; }
	internal int Number { get; set; }
	internal GameObject Body { get; set; }
	internal GameObject Block { get; set; }
	internal Model Whole { get; set; }
	internal Model Broken { get; set; }

	BarrelState _shown;
	bool _checked;
	float _taken;
	GameObject _culprit;
	TimeUntil _fuse, _flames, _later;
	bool _waits;

	static ZombiesMode Mode => ZombiesMode.Current;
	static SoundLibrary Sounds => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;

	Vector3 At => Plan.Shape.At.Position;
	Vector3 Upward => Plan.Shape.At.Rotation.Up;
	bool Lies => Upward.z < 0.5f;

	// It belongs to the map, which can cover it
	GameObject IBlastTarget.Whole => GameObject;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		// Barrels have no owner, so whoever isn't the host has to say so, see the guns
		if ( !Networking.IsHost || damage.Damage <= 0 || damage.Tags.Contains( "slash" ) || damage.Tags.Contains( "blunt" ) || damage.Tags.Contains( "melee" ) ) return;
		Hit( damage.Damage, damage.Attacker );
	}

	/// <summary>On the host.</summary>
	internal void Hit( float amount, GameObject culprit )
	{
		if ( Mode is not { } mode || mode.BarrelOf( Number ) == BarrelState.Burst ) return;
		if ( culprit.IsValid() ) _culprit = culprit;
		_taken += amount;
		if ( mode.BarrelOf( Number ) == BarrelState.Burning ) return;
		mode.SetBarrel( Number, BarrelState.Burning );
		_fuse = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Plan is null || Mode is not { } mode ) return;
		switch ( mode.BarrelOf( Number ) )
		{
			case BarrelState.Whole:
				(_taken, _waits) = (0, false);
				return;
			case BarrelState.Burst:
				_taken = 0;
				return;
		}
		if ( _taken < Strength )
		{
			if ( !_fuse ) return;
			_fuse = FuseTime;
			_taken += Game.Random.Float( FuseLeast, FuseMost );
			return;
		}
		// Not all of them in the same moment
		if ( !_waits ) (_waits, _later) = (true, mode.SinceBarrel < 0.05f ? Game.Random.Float( ChainTime ) : 0);
		if ( !_later ) return;
		mode.SetBarrel( Number, BarrelState.Burst );
		Blasts.Hurt( Radius, MostDamage, LeastDamage, At + Vector3.Up * BlastHeight, GameObject, _culprit.IsValid() ? _culprit : null, null, MostDamage );
		(_taken, _waits, _culprit) = (0, false, null);
	}

	protected override void OnUpdate()
	{
		if ( Plan is null || Mode is not { } mode ) return;
		var state = mode.BarrelOf( Number );
		if ( state != _shown || !_checked )
		{
			_shown = state;
			Show( state );
			if ( _checked ) Hear( state );
			_checked = true;
		}
		if ( state != BarrelState.Burning || !_flames ) return;
		_flames = FuseTime;
		Sounds?.PlayAt( "barrel_fuse", At );
		Effects.Play( Scene, Flames, At + (Lies ? Upward * HalfHeight + Vector3.Up * 14 : Upward * Top) );
	}

	void Hear( BarrelState state )
	{
		if ( state == BarrelState.Burning )
		{
			_flames = 0;
			Effects.Play( Scene, Ignite, At + (Lies ? Upward * HalfHeight - Vector3.Up * 30 : Vector3.Zero) );
			// The scripts ask for one that this map doesn't have
			Sounds?.PlayAt( Sounds.FirstOf( "Ignition_redbarrel", "ignite" ), At );
		}
		if ( state != BarrelState.Burst ) return;
		Sounds?.PlayAt( "exp_barrel", At );
		Effects.Play( Scene, Explode, At + Vector3.Up * 4 );
	}

	void Show( BarrelState state )
	{
		bool burst = state == BarrelState.Burst;
		if ( Body.IsValid() )
		{
			Body.WorldTransform = burst && Lies ? new Transform( At + Upward * HalfHeight - Vector3.Up * HalfHeight, Plan.Shape.At.Rotation * Rotation.FromRoll( 90 ) ) : Plan.Shape.At;
			var look = burst && Broken is not null ? Broken : Whole;
			if ( Body.GetComponentInChildren<ModelRenderer>( true ) is { } renderer ) renderer.Model = look;
			if ( Body.GetComponentInChildren<ModelCollider>( true ) is { } collider ) collider.Model = look;
		}
		if ( !Block.IsValid() || Block.Enabled == !burst ) return;
		Block.Enabled = !burst;
		if ( _checked && Networking.IsHost ) Scene.NavMesh.RequestTilesGeneration( BBox.FromPositionAndSize( At, 150 ) );
	}
}
