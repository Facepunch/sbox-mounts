namespace IdTech3.jedi;

public abstract partial class JediWeapon
{
	private static readonly Vector3 ViewModelOffset = new( 18, -8, -10 );

	/// <summary>Server fallback from codemp/game/bg_weapons.c, in forward/left/world-up units.</summary>
	public Vector3 SourceMuzzleOffset => WeaponId switch
	{
		JediWeaponId.Bowcaster => new( 12, -2, -6 ),
		JediWeaponId.Repeater => new( 12, -4.5f, -6 ),
		JediWeaponId.RocketLauncher => new( 12, -8, -4 ),
		JediWeaponId.Thermal or JediWeaponId.DetPack => new( 12, 0, -4 ),
		JediWeaponId.TripMine => new( 12, 0, -10 ),
		_ => new( 12, -6, -6 )
	};

	/// <summary>Resolve the firing position independently of the eye ray used to select the target.</summary>
	public Vector3 GetShotOrigin( Ray sight )
	{
		if ( !IsHeld )
			return sight.Position;
		if ( Owner.IsValid() && !Owner.ThirdPerson )
		{
			if ( ViewModel.IsValid() && ViewModel.Enabled && !IsProxy && WeaponModel != null )
				return GetMuzzleTransform().Position;
			// Remote players have no local first-person model on the host. Rebuild its same layout.
			if ( GetComponent<SkinnedModelRenderer>( true )?.Model is { IsError: false } model )
			{
				var localMuzzle = new Vector3( model.Bounds.Maxs.x, model.Bounds.Center.y, model.Bounds.Center.z );
				return GetViewWeaponTransform( Owner.EyeTransform ).PointToWorld( localMuzzle );
			}
		}
		if ( WorldModel.IsValid() && WorldModel.GetComponent<BaseWeaponModel>()?.MuzzleGameObject is { IsValid: true } worldMuzzle )
			return worldMuzzle.WorldPosition;
		var rotation = Rotation.LookAt( sight.Forward );
		var offset = SourceMuzzleOffset;
		return sight.Position + sight.Forward * offset.x + rotation.Left * offset.y + Vector3.Up * offset.z;
	}

	private Transform PresentationMuzzle()
	{
		var model = Owner.IsValid() && Owner.ThirdPerson ? WorldModel : ViewModel;
		var muzzle = model.IsValid() ? model.GetComponent<BaseWeaponModel>()?.MuzzleGameObject : null;
		return muzzle.IsValid() ? muzzle.WorldTransform : GetMuzzleTransform();
	}

	/// <summary>Original CG_CalcMuzzlePoint: aiming is independent of cosmetic weapon bob.</summary>
	public Ray GetTargetingRay( Ray sight )
	{
		if ( !Owner.IsValid() || !IsHeld )
			return sight;
		if ( Owner.ThirdPerson )
			sight = new Ray( Owner.EyePosition, Owner.EyeTransform.Forward );
		var offset = WeaponId is JediWeaponId.Disruptor or JediWeaponId.StunBaton ? Vector3.Zero : SourceMuzzleOffset;
		var rotation = Rotation.LookAt( sight.Forward );
		return new Ray( sight.Position + sight.Forward * offset.x + rotation.Left * offset.y + Vector3.Up * offset.z, sight.Forward );
	}

	public SceneTraceResult TraceCrosshair( Ray sight, bool dynamic = true )
	{
		var ray = dynamic ? GetTargetingRay( sight ) : sight;
		return Scene.Trace.Ray( ray.Position, ray.Position + ray.Forward * 8192 ).UseHitboxes()
			.IgnoreGameObjectHierarchy( Holder?.GameObject ?? GameObject ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "viewmodel", "jedi_projectile" ).Run();
	}

	public Ray ResolveLaunchRay( Ray sight, float radius = 0 )
	{
		if ( !IsHeld || WeaponId == JediWeaponId.StunBaton )
			return sight;
		var ignore = Holder?.GameObject ?? GameObject;
		var target = TraceCrosshair( sight ).EndPosition;
		var eye = Owner.IsValid() ? Owner.EyePosition : sight.Position;
		var muzzle = GetShotOrigin( sight );
		var obstruction = Scene.Trace.Ray( eye, muzzle ).Size( new Vector3( radius * 2 ) )
			.IgnoreGameObjectHierarchy( ignore ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "viewmodel", "jedi_projectile" ).Run();
		// A barrel pushed through cover cannot launch a projectile on the far side.
		if ( obstruction.StartedSolid )
			muzzle = eye;
		else if ( obstruction.Hit )
			muzzle = obstruction.EndPosition - (muzzle - eye).Normal * .1f;
		var direction = target - muzzle;
		return new Ray( muzzle, direction.Dot( sight.Forward ) > 0 ? direction.Normal : sight.Forward );
	}
}
