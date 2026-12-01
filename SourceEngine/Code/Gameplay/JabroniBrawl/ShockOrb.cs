namespace Source1.JabroniBrawl;

public sealed class ShockOrb : Projectile
{
	SoundHandle _flight;
	bool _detonated;

	protected override bool DrawModel => false;
	protected internal override BlastMode Blast => BlastMode.Traced;

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Visual.IsValid() ) return;
		MountedEffects.Attach( "jb_proj_shock", Visual, MountName );
		if ( Sounds.Sound( "JB.Projectile.ShockOrb.Flight", MountName ) is { } sound )
			_flight = Visual.PlaySound( sound );
	}

	protected override void Hit( SceneTraceResult contact )
	{
		if ( contact.HasTag( "source1_sky" ) )
		{
			Expire();
			return;
		}

		WorldPosition += contact.Normal;
		Detonate( combo: false, Rotation.LookAt( contact.Normal ) );
	}

	internal void Combo( GameObject attacker )
	{
		if ( _detonated ) return;
		Attacker = attacker;
		Damage = 247;
		Radius = 250;
		Detonate( combo: true, WorldRotation );
	}

	void Detonate( bool combo, Rotation rotation )
	{
		if ( _detonated ) return;
		_detonated = true;
		Explode( particle: combo ? "shock_explode_large" : "shock_explode", rotation: rotation,
			sound: combo ? "JB.Projectile.ShockOrb.ExplodeBig" : "JB.Projectile.ShockOrb.Explode" );
	}

	protected override void OnDestroy()
	{
		_flight?.Stop();
		base.OnDestroy();
	}
}
