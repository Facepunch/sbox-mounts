namespace Source1.Bgt;

public sealed class Crossbow : ProjectileWeapon
{
	readonly ScopeOverlay _overlay = new( "hud/overlays/scope_crossbow" );

	public Crossbow()
	{
		Secondary = SecondaryFires.Zoom;
		SecondaryAutomatic = false;
	}

	bool ShowScope => IsZoomed && HasOwner && !Owner.ThirdPerson;

	public override void SecondaryAttack()
	{
		var wasZoomed = IsZoomed;
		base.SecondaryAttack();
		if ( wasZoomed != IsZoomed ) Sounds.PlayWeaponSound( this, IsZoomed ? "special1" : "special2" );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( ViewModel.IsValid() ) ViewModel.Tags.Set( "sniper_scoped", ShowScope );
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( !ShowScope ) Mount.DrawCrosshair( this, painter, center );
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		if ( ShowScope ) _overlay.Draw( painter, Scene.Camera );
	}

	protected override (Vector3 Origin, Vector3 Velocity) LaunchTransform( Vector3 eye, Vector3 forward, Vector3 inherited, ThrowStyle style ) =>
		(eye, forward * 1700);
}

[WeaponProjectile( Projectile.Kinds.BgtBolt, Model = "models/crossbow_bolt.mdl" )]
public sealed class Bolt : Projectile
{
	protected override float Gravity => Scene.PhysicsWorld.Gravity.Length * 0.05f;
	protected override float TraceRadius => 1;

	protected override void Hit( SceneTraceResult tr )
	{
		if ( !tr.HasTag( "source1_sky" ) )
		{
			PlayImpact( tr, Npcs.IsCharacter( tr.GameObject ) ? "Weapon_Crossbow.Hitflesh" : "Weapon_Crossbow.Hit", surfaceSound: false );
			DamageVictim( tr, [DamageTags.Bullet], hitboxTags: true );
		}
		GameObject.Destroy();
	}
}
