namespace CreationEngine;

/// <summary>
/// The arms that hold a weapon in first person.
/// </summary>
[Hide]
public sealed class CreationWeaponView : BaseWeaponModel
{
	CreationWeapon weapon;
	GameObject eye;
	TimeUntil idles;
	bool isIdle, isHeld;

	/// <summary>What's on the arms' bones, and where it is on whatever it's on.</summary>
	readonly Dictionary<GameObject, Transform> attached = [];

	/// <summary>What's carried by a bone that it's not on, and how much.</summary>
	readonly Dictionary<GameObject, (GameObject Bone, float Amount)> following = [];

	internal void Build( CreationWeapon weapon )
	{
		this.weapon = weapon;
		MuzzleEffect = EjectBrass = TracerEffect = null;

		Renderer = AddComponent<SkinnedModelRenderer>();
		Renderer.Model = weapon.ArmsModel;
		Renderer.UseAnimGraph = false;
		Renderer.CreateBoneObjects = true;

		// It has bones only once it's there.
		GameObject.Enabled = true;
		eye = weapon.ViewBone is null ? null : Renderer.GetBoneObject( weapon.ViewBone );
		var held = new GameObject( Renderer.GetBoneObject( weapon.HandBone ) ?? GameObject, true, "Weapon" );
		held.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		held.LocalTransform = new Transform( 0, Units.Facing.Inverse );
		weapon.AddHeld( held, weapon.ViewWeaponModel ?? weapon.DrawnModel, Renderer );
		foreach ( var renderer in GetComponentsInChildren<ModelRenderer>( true ) )
		{
			Overlay( renderer );
			if ( renderer != Renderer )
				attached[renderer.GameObject] = renderer.LocalTransform;
		}

		float duration = string.IsNullOrEmpty( weapon.DrawClip ) ? 0 : DurationOf( weapon.DrawClip );
		if ( duration > 0 )
			Play( weapon.DrawClip, 0, duration, duration / Math.Max( weapon.DeployTime, 0.1f ) );
		else
			Idle();
	}

	/// <summary>Have something be seen like the arms are.</summary>
	internal static void Overlay( ModelRenderer renderer )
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
	/// <param name="clip">Its name.</param>
	/// <param name="start">How much of it is left out.</param>
	/// <param name="duration">How long it takes.</param>
	/// <param name="rate">How fast it is.</param>
	/// <param name="stays">Whether to stay at its end instead.</param>
	public void Play( string clip, float start, float duration, float rate, bool stays = false )
	{
		if ( string.IsNullOrEmpty( clip ) )
			return;
		isIdle = false;
		isHeld = stays;
		idles = duration / rate;
		Renderer.PlaybackRate = rate;
		Renderer.Sequence.Blending = true;
		Renderer.Sequence.Looping = false;
		Renderer.Sequence.Name = clip;
		Renderer.Sequence.Time = start;
	}

	/// <summary>
	/// Keep on playing an animation until there's another.
	/// </summary>
	public void Hold( string clip )
	{
		if ( string.IsNullOrEmpty( clip ) )
			return;
		isIdle = false;
		isHeld = true;
		Loop( clip );
	}

	/// <summary>Change how fast what's being played is.</summary>
	public void SetRate( float rate ) => Renderer.PlaybackRate = rate;

	/// <summary>Go back to being idle.</summary>
	public void Idle()
	{
		isHeld = false;
		if ( isIdle )
			return;
		isIdle = true;
		Loop( weapon.IdleClip );
	}

	void Loop( string clip )
	{
		Renderer.PlaybackRate = 1;
		Renderer.Sequence.Blending = true;
		Renderer.Sequence.Looping = true;
		Renderer.Sequence.Name = clip;
		Renderer.Sequence.Time = 0;
	}

	protected override void OnUpdate()
	{
		if ( weapon.IsValid() && Renderer.IsValid() && !isHeld && idles )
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

		// They're made to be seen from a bone, which moves.
		var origin = eye.IsValid() ? Unstretched( eye ).Position : default;

		WorldScale = new Vector3( 1, stretch, stretch );
		WorldRotation = view.Rotation;
		WorldPosition = view.Position - view.Rotation * (origin * WorldScale);

		foreach ( var go in attached.Keys )
		{
			if ( go.IsValid() )
				Stretch( go );
		}
	}

	/// <summary>
	/// Have something be carried by a bone that it's not on.
	/// </summary>
	/// <param name="go">What's carried.</param>
	/// <param name="bone">The bone.</param>
	/// <param name="amount">How far from where it is by itself to the bone it is.</param>
	public void Follow( GameObject go, GameObject bone, float amount ) => following[go] = (bone, amount);

	/// <summary>Where something is from the arms, before they're stretched.</summary>
	Transform Unstretched( GameObject go )
	{
		if ( go == GameObject )
			return global::Transform.Zero;

		var parent = Unstretched( go.Parent );
		var place = parent.ToWorld( attached.TryGetValue( go, out var local ) ? local : go.LocalTransform );
		if ( following.TryGetValue( go, out var carried ) && carried.Amount > 0 && carried.Bone.IsValid() )
			place = global::Transform.Lerp( place, Unstretched( carried.Bone ).ToWorld( new Transform( 0, Units.Facing.Inverse ) ), carried.Amount, true );
		return place;
	}

	/// <summary>
	/// Only what's drawn by the arms themselves is stretched along with them. Objects are instead scaled along the axes
	/// of every bone that they're below, so they have to be moved, turned and scaled to where the arms are drawn.
	/// </summary>
	void Stretch( GameObject go )
	{
		var place = Unstretched( go );
		Vector3 Along( Vector3 axis ) => WorldRotation * (place.Rotation * axis * WorldScale);

		Vector3 forward = Along( Vector3.Forward ), left = Along( Vector3.Left ), up = Along( Vector3.Up );
		var scale = new Vector3( forward.Length, left.Length, up.Length );
		go.WorldTransform = new Transform( WorldPosition + WorldRotation * (place.Position * WorldScale), Rotation.LookAt( forward, up ), scale );
	}
}
