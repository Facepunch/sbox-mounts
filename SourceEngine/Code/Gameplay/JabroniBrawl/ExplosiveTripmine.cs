namespace Source1.JabroniBrawl;

public sealed class ExplosiveTripmine : PlacedTripmine, Component.IPressable
{
	protected override string SoundPrefix => "JB.Projectile.Tripmine_Explosive";
	protected override string BeamMaterial => "sprites/laserbeam";
	protected override Color BeamColor => Color.Red;
	protected override float TriggerDelay => 0.3f;

	internal static void Place( GameObject owner, SceneTraceResult surface )
		=> Place<ExplosiveTripmine>( owner, surface, "models/weapons/w_tripmine_placed.mdl", 140, 350 );

	protected override void OnTriggered()
	{
		var normal = WorldRotation.Up;
		var surface = Scene.Trace.Ray( WorldPosition + normal * 8, WorldPosition - normal * 32 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( surface.Hit && !surface.StartedSolid )
		{
			WorldPosition = surface.EndPosition + surface.Normal * 0.6f;
			Scorch( surface.GameObject, WeaponEffects.DecalTransform( surface.GameObject, surface.HitPosition, surface.Normal ), MountName, large: true );
		}
		Explode( particle: "jb_explosion_base", sound: $"{SoundPrefix}.Explode" );
	}

	bool IPressable.CanPress( IPressable.Event e ) => !Triggered;

	bool IPressable.Press( IPressable.Event e )
	{
		RequestTrigger( e.Source.GameObject );
		return true;
	}

	[Rpc.Host]
	void RequestTrigger( GameObject source )
	{
		var player = source?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || Rpc.Caller != Connection.Local && player.Network.Owner != Rpc.Caller ) return;
		if ( player.EyeTransform.Position.DistanceSquared( WorldPosition ) > 80 * 80 ) return;
		Trigger();
	}
}
