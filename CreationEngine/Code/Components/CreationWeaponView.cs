namespace CreationEngine;

/// <summary>
/// The arms that hold a weapon in first person.
/// </summary>
[Hide]
public sealed class CreationWeaponView : BaseWeaponModel
{
	CreationWeapon weapon;
	TimeUntil idles;
	bool isIdle;

	internal void Build( CreationWeapon weapon )
	{
		this.weapon = weapon;
		MuzzleEffect = EjectBrass = TracerEffect = null;

		Renderer = AddComponent<SkinnedModelRenderer>();
		Renderer.Model = weapon.ArmsModel;
		Renderer.UseAnimGraph = false;
		Renderer.CreateBoneObjects = true;
		Overlay( Renderer );

		// It has bones only once it's there.
		GameObject.Enabled = true;
		var held = new GameObject( Renderer.GetBoneObject( weapon.HandBone ) ?? GameObject, true, "Weapon" );
		held.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		held.LocalTransform = new Transform( 0, Units.Facing.Inverse );
		var renderer = held.AddComponent<ModelRenderer>();
		renderer.Model = weapon.ViewWeaponModel ?? weapon.DrawnModel;
		Overlay( renderer );

		float duration = string.IsNullOrEmpty( weapon.DrawClip ) ? 0 : DurationOf( weapon.DrawClip );
		if ( duration > 0 )
			Play( weapon.DrawClip, 0, duration, duration / Math.Max( weapon.DeployTime, 0.1f ) );
		else
			Idle();
	}

	static void Overlay( ModelRenderer renderer )
	{
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
	}

	float DurationOf( string clip )
	{
		Renderer.Sequence.Name = clip;
		return Renderer.Sequence.Duration;
	}

	/// <summary>
	/// Play an animation, and then go back to being idle.
	/// </summary>
	public void Play( string clip, float start, float duration, float rate )
	{
		if ( string.IsNullOrEmpty( clip ) )
			return;
		isIdle = false;
		idles = duration / rate;
		Renderer.PlaybackRate = rate;
		Renderer.Sequence.Blending = true;
		Renderer.Sequence.Looping = false;
		Renderer.Sequence.Name = clip;
		Renderer.Sequence.Time = start;
	}

	void Idle()
	{
		if ( isIdle )
			return;
		isIdle = true;
		Renderer.PlaybackRate = 1;
		Renderer.Sequence.Blending = true;
		Renderer.Sequence.Looping = true;
		Renderer.Sequence.Name = weapon.IdleClip;
		Renderer.Sequence.Time = 0;
	}

	protected override void OnUpdate()
	{
		if ( weapon.IsValid() && Renderer.IsValid() && idles )
			Idle();
	}

	/// <summary>
	/// Put the arms in front of a camera, as seen through their own lens.
	/// </summary>
	public void Place( CameraComponent camera, in CameraView view )
	{
		var rect = camera.ScreenRect;
		float aspect = rect.Height > 0 ? rect.Width / rect.Height : Screen.Aspect;
		float tangent = MathF.Tan( view.FieldOfView.DegreeToRadian() / 2 );
		if ( camera.FovAxis == CameraComponent.Axis.Horizontal ) tangent /= aspect;
		float lens = MathF.Tan( weapon.ViewFieldOfView.DegreeToRadian() / 2 );
		float stretch = tangent / lens;

		WorldScale = new Vector3( 1, stretch, stretch );
		WorldRotation = view.Rotation;
		WorldPosition = view.Position - view.Rotation * (weapon.ViewOrigin * WorldScale);
	}
}
