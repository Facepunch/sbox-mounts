using System;

namespace EvolutionEngine;

/// <summary>Shows the weapon and its attacks on the player's body.</summary>
public sealed partial class WarframeMelee
{
	const float BlendIn = 0.08f, BlendOut = 0.22f, ClipBlend = 0.09f;
	/// <summary>The bones of the hands and of what they hold, which are not part of <see cref="MeleeBody"/>.</summary>
	const string HoldR = "hold_R", HoldL = "hold_L";
	/// <summary>The second weapon of a pair, or null.</summary>
	[Property] public Model OffHand { get; set; }
	/// <summary>The game's animation of a character that stands still with such a weapon.</summary>
	[Property] public string HoldClip { get; set; }

	bool HasOffHand => OffHand is not null;

	readonly Transform[] _joints = new Transform[MeleeClip.JointCount], _keptJoints = new Transform[MeleeClip.JointCount], _holdJoints = new Transform[MeleeClip.JointCount];
	Transform[] _hold = [];
	MeleeBody _body;
	SkinnedModelRenderer _posed;
	GameObject _offHand;
	readonly List<TrailRenderer> _trails = [];
	float _weight, _sinceBlend = 1, _punch;
	/// <summary>Whether the left hand is on the weapon, from 0 to 1.</summary>
	float _bodyGrip;
	bool _hasPose;
	/// <summary>The weapon's place on the bone that holds it.</summary>
	Transform _onHold = global::Transform.Zero;
	/// <summary>Who has the camera behind them because of this weapon, and whether it was there before.</summary>
	PlayerController _viewer;
	bool _wasThirdPerson;
	/// <summary>The button that changes the view, which does nothing while they hold this.</summary>
	string _viewButton;

	protected override void OnUpdate()
	{
		// Players switch weapons in their own update, and this one still gets its update of that frame after it was put away.
		if ( !Active ) return;
		if ( Dropped.IsValid() && Dropped.Enabled == IsHeld ) Dropped.Enabled = !IsHeld;
		KeepThirdPerson();
		Advance();
		_sinceBlend += Time.Delta;
		_weight = Math.Clamp( _weight + Time.Delta / (IsAttacking ? BlendIn : -BlendOut), 0, 1 );
		if ( _weight <= 0 && _phase == Phase.Recover ) _phase = Phase.Idle;
		_punch = MathX.Lerp( _punch, 0, 1 - MathF.Exp( -Time.Delta * 9 ) );
		ShowBody();
		ShowSwing();
		ShowTrails();
		base.OnUpdate();
	}

	protected override void OnDisabled()
	{
		_phase = Phase.Idle;
		_weight = 0;
		Release( ref _posed );
		ReturnView();
		StopEffects();
		Finish( _heldEffects );
		base.OnDisabled();
	}

	static void Release( ref SkinnedModelRenderer renderer )
	{
		if ( renderer.IsValid() ) renderer.ClearPhysicsBones();
		renderer = null;
	}

	/// <summary>The next clip starts from here.</summary>
	void KeepPose()
	{
		if ( _hasPose && _weight > 0 ) SampleJoints( _progress );
		else return;
		_joints.CopyTo( _keptJoints, 0 );
		_sinceBlend = 0;
	}

	void SampleJoints( float progress )
	{
		var clip = _phase == Phase.Windup ? _windup ?? _clip : _clip;
		clip.Sample( progress, _joints );
		if ( _sinceBlend >= ClipBlend ) return;
		for ( int i = 0; i < _joints.Length; i++ ) _joints[i] = global::Transform.Lerp( _keptJoints[i], _joints[i], _sinceBlend / ClipBlend, true );
	}

	/// <summary>Where the left hand is on the weapon of the right hand, or null when it does not hold it.</summary>
	Vector3? OnHandle( Transform[] joints )
	{
		// How far the hand's joint is from what it holds, in inches.
		const float reach = 7.5f;
		var place = joints[(int)MeleeJoint.WeaponR].PointToLocal( joints[(int)MeleeJoint.HandL].Position );
		// The part below the right hand is all handle, and so is about as much above it. The rest can be sharp.
		return !HasOffHand && place.WithZ( 0 ).Length < reach && place.z > BladeBottom - 5 && place.z < MathF.Max( 4, -BladeBottom - 5 ) ? place : null;
	}

	static Transform Bind( Model model, string bone ) => model.GetBoneTransform( bone ).WithScale( 1 );

	/// <summary>The weapon's place in the right hand of the body.</summary>
	Transform BodyGrip( Model model )
	{
		var hand = Bind( model, "hand_R" ).ToLocal( Bind( model, HoldR ) );
		return hand.ToWorld( _onHold ).WithScale( 1 );
	}

	/// <summary>Poses the body for a moment of the clip, and returns where its model is in the world.</summary>
	Transform? TryPose( float progress )
	{
		if ( !FindBody() ) return null;
		SampleJoints( progress );
		_hasPose = true;
		PoseBody( _joints, _move is not (MeleeMove.Slam or MeleeMove.HeavySlam or MeleeMove.Slide) );
		return HolderRenderer.WorldTransform;
	}

	bool FindBody()
	{
		if ( HolderRenderer is not { } renderer || !renderer.IsValid() || renderer.Model is null || Library?.Body( renderer.Model ) is not { IsUsable: true } body ) return false;
		_body = body;
		return true;
	}

	void PoseBody( Transform[] joints, bool leans )
	{
		var renderer = HolderRenderer;
		var turn = Rotation.Identity;
		float lean = 0;
		if ( Owner is { } player && player.IsValid() )
		{
			turn = renderer.WorldRotation.Inverse * Rotation.FromYaw( player.EyeAngles.yaw );
			if ( leans ) lean = Math.Clamp( player.EyeAngles.pitch, -50, 50 ) * 0.6f;
		}
		var grip = BodyGrip( renderer.Model );
		_body.Pose( joints, turn, lean, grip, HasOffHand ? _body.Mirror( grip ) : null, OnHandle( joints ) );
	}

	void ShowBody()
	{
		var renderer = HolderRenderer;
		if ( _posed.IsValid() && _posed != renderer ) Release( ref _posed );
		if ( !renderer.IsValid() || !renderer.SceneModel.IsValid() || !FindBody() )
		{
			// The body would stay in its last pose, for example when the mount has reloaded.
			Release( ref _posed );
			return;
		}
		bool holds = PoseHold( renderer );
		bool attacks = _weight > 0 && _clip is not null;
		if ( !holds && !attacks )
		{
			Release( ref _posed );
			return;
		}
		_posed = renderer;
		var joints = holds ? _holdJoints : _joints;
		if ( attacks && TryPose( _progress ) is not null ) joints = _joints;
		float weight = attacks ? Ease( _weight ) : 0;
		for ( int i = 0; i < _body.Count; i++ )
		{
			if ( !holds || !MeleeBody.IsUpper( i ) ) Override( renderer, _body.BoneAt( i ), _body[i], weight );
			else renderer.SetBoneTransform( _body.BoneAt( i ), attacks ? global::Transform.Lerp( _hold[i], _body[i], weight, true ) : _hold[i] );
		}
		var (right, left) = (_body.RightHand, _body.LeftHand);
		if ( holds )
		{
			right = global::Transform.Lerp( _hold[MeleeBody.HandR], right, weight, true );
			left = global::Transform.Lerp( _hold[MeleeBody.HandL], left, weight, true );
			weight = 1;
		}
		// The weapon would move in the hand otherwise, as the player's own animations move this bone.
		SetHold( HoldR, right, "hand_R" );
		if ( HasOffHand ) SetHold( HoldL, left, "hand_L" );
		_bodyGrip = _bodyGrip.Approach( HasOffHand || OnHandle( joints ) is not null ? 1 : 0, Time.Delta * 10 );
		CloseLeftHand( renderer, left, weight, _bodyGrip );

		void SetHold( string bone, Transform hand, string handBone )
		{
			if ( renderer.Model.Bones.GetBone( bone ) is { } hold )
				Override( renderer, hold, hand.ToWorld( Bind( renderer.Model, handBone ).ToLocal( Bind( renderer.Model, bone ) ) ), weight );
		}
	}

	/// <summary>Finds out how the upper body holds the weapon between attacks. The player's own animations move the legs and the hips.</summary>
	bool PoseHold( SkinnedModelRenderer renderer )
	{
		if ( Library.Clip( HoldClip ) is not { } clip || !renderer.TryGetBoneTransformAnimation( _body.BoneAt( 0 ), out var hips ) ) return false;
		clip.Sample( Time.Now / MathF.Max( clip.Duration, 0.1f ) % 1, _holdJoints );
		PoseBody( _holdJoints, true );
		if ( _hold.Length != _body.Count ) _hold = new Transform[_body.Count];
		var shift = renderer.WorldTransform.PointToLocal( hips.Position ) - _body[0].Position;
		for ( int i = 0; i < _hold.Length; i++ ) _hold[i] = _body[i].WithPosition( _body[i].Position + shift );
		return true;
	}

	static float Ease( float x ) => x * x * (3 - 2 * x);

	/// <summary>Blends a bone from its own animation to a place in the space of the model.</summary>
	static void Override( SkinnedModelRenderer renderer, BoneCollection.Bone bone, Transform target, float weight )
	{
		if ( weight < 1 && renderer.TryGetBoneTransformAnimation( bone, out var own ) )
			target = global::Transform.Lerp( renderer.WorldTransform.ToLocal( own ).WithScale( 1 ), target, weight, true );
		renderer.SetBoneTransform( bone, target );
	}

	/// <summary>Gives the left hand the same grip as the right one, which has the weapon of the player's own animation.</summary>
	/// <param name="closed">From 0 for the player's own animation to 1 for the grip.</param>
	static void CloseLeftHand( SkinnedModelRenderer renderer, Transform hand, float weight, float closed )
	{
		var model = renderer.Model;
		if ( Own( "hand_R" ) is not { } ownRight || Own( "hand_L" ) is not { } ownLeft ) return;
		var (bindRight, bindLeft) = (Bind( model, "hand_R" ), Bind( model, "hand_L" ));
		hand = global::Transform.Lerp( ownLeft, hand, weight, true );
		foreach ( var bone in model.Bones.AllBones )
		{
			if ( !bone.Name.StartsWith( "finger_", StringComparison.Ordinal ) || !bone.Name.EndsWith( "_R", StringComparison.Ordinal ) ) continue;
			var name = bone.Name[..^1] + "L";
			if ( Own( bone.Name ) is not { } right || Own( name ) is not { } left ) continue;
			// Bones on both sides don't have mirrored axes, so this compares them with how they are in the model.
			var place = MeleeBody.Flip( bindRight.ToWorld( ownRight.ToLocal( right ) ) );
			place.Rotation = place.Rotation * MeleeBody.Flip( Bind( model, bone.Name ) ).Rotation.Inverse * Bind( model, name ).Rotation;
			renderer.SetBoneTransform( model.Bones.GetBone( name ), hand.ToWorld( global::Transform.Lerp( ownLeft.ToLocal( left ), bindLeft.ToLocal( place ), closed * weight, true ) ) );
		}

		Transform? Own( string name )
			=> model.Bones.GetBone( name ) is { } own && renderer.TryGetBoneTransformAnimation( own, out var place ) ? renderer.WorldTransform.ToLocal( place ).WithScale( 1 ) : null;
	}

	// ---- Camera ----

	/// <summary>The game's attacks turn the whole body and are made to be seen from behind, so the view stays there until the player takes another weapon.</summary>
	void KeepThirdPerson()
	{
		var player = IsHeld && !IsProxy && Owner.IsValid() ? Owner : null;
		if ( _viewer != player )
		{
			ReturnView();
			_viewer = player;
			_wasThirdPerson = player?.ThirdPerson ?? false;
			_viewButton = player?.ToggleCameraModeButton;
		}
		if ( player is null ) return;
		player.ThirdPerson = true;
		player.ToggleCameraModeButton = "";
	}

	void ReturnView()
	{
		if ( _viewer.IsValid() )
		{
			_viewer.ThirdPerson = _wasThirdPerson;
			_viewer.ToggleCameraModeButton = _viewButton;
		}
		_viewer = null;
	}

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( _punch < 0.01f ) return;
		view.Rotation *= new Angles( MathF.Sin( Time.Now * 47 ) * _punch * 0.5f, MathF.Sin( Time.Now * 39 ) * _punch * 0.3f, MathF.Sin( Time.Now * 31 ) * _punch * 0.5f );
	}

	// ---- Models ----

	protected override void CreateWorldModel()
	{
		base.CreateWorldModel();
		if ( !WorldModel.IsValid() ) return;
		// Addons can move the weapon to another parent later, after which this can't be told from it.
		_onHold = WorldModel.GetComponentInChildren<BaseWeaponModel>( true )?.Renderer is { } held ? WorldModel.LocalTransform.ToWorld( WorldModel.WorldTransform.ToLocal( held.WorldTransform ) ) : global::Transform.Zero;
		ShowHeld();
		if ( HolderRenderer is not { Model: { } model } renderer ) return;
		if ( WorldModel.GetComponentInChildren<BaseWeaponModel>( true )?.Renderer is { } weapon ) AddTrail( weapon.GameObject );
		if ( !HasOffHand || renderer.GetBoneObject( HoldL ) is not { } parent || Library?.Body( model ) is not { IsUsable: true } body ) return;
		_offHand = AddOffHand( parent, Bind( model, "hand_L" ).ToLocal( Bind( model, HoldL ) ).ToLocal( body.Mirror( BodyGrip( model ) ) ) );
		AddTrail( _offHand );
	}

	protected override void DestroyWorldModel()
	{
		StopEffects();
		Finish( _heldEffects );
		base.DestroyWorldModel();
		_offHand?.Destroy();
		_offHand = null;
	}

	/// <summary>The player always sees these weapons in third person.</summary>
	protected override void CreateViewModel() { }

	GameObject AddOffHand( GameObject parent, Transform place )
	{
		var second = new GameObject( parent, true, "offhand" ) { LocalTransform = place.WithScale( 1 ), NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved };
		second.AddComponent<ModelRenderer>().Model = OffHand;
		return second;
	}

	// ---- Effects ----

	/// <summary>A ribbon that is as wide as the upper part of the weapon, for one without trails of its own.</summary>
	void AddTrail( GameObject weapon )
	{
		if ( Application.IsDedicatedServer || HasTrails ) return;
		var end = new GameObject( weapon, true, "trail" ) { LocalPosition = Vector3.Up * BladeTop * 0.68f, NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved };
		var trail = end.AddComponent<TrailRenderer>();
		trail.LifeTime = 0.16f;
		trail.MaxPoints = 48;
		trail.PointDistance = 3;
		trail.Emitting = false;
		trail.Opaque = false;
		trail.CastShadows = false;
		trail.BlendMode = BlendMode.Lighten;
		trail.Color = new Gradient( new Gradient.ColorFrame( 0, new Color( 0.55f, 0.75f, 1, 0.35f ) ), new Gradient.ColorFrame( 1, new Color( 0.55f, 0.75f, 1, 0 ) ) );
		trail.Width = BladeTop * 0.6f;
		_trails.Add( trail );
	}

	void ShowTrails()
	{
		_trails.RemoveAll( x => !x.IsValid() );
		if ( _trails.Count == 0 ) return;
		bool cuts = _phase == Phase.Strike && _attack.Sweeps.Any( x => _progress >= x.Start - 0.04f && _progress <= x.End );
		foreach ( var trail in _trails ) trail.Emitting = cuts;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowSlam( Vector3 position, float radius, bool heavy )
	{
		PlaySlam( position, heavy );
		if ( Application.IsDedicatedServer || ShowGameSlam( position, heavy ) ) return;
		var wave = new GameObject( true, "slam" ) { NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved, WorldPosition = position + Vector3.Up * 3 };
		wave.AddComponent<SlamWave>().Radius = radius;
	}

	public override void DrawHud( Painter hud, Vector2 crosshair )
	{
		hud.Fill = Color.White;
		hud.Circle( crosshair, 2 );
		if ( ComboHits == 0 || _comboLeft <= 0 ) return;
		hud.TextStyle = TextStyle.Default with { FontSize = 22, Color = Color.White.WithAlpha( Math.Clamp( _comboLeft * 2, 0, 1 ) ), Alignment = TextFlag.Center };
		hud.Text( ComboLevel > 1 ? $"{ComboHits} hits   {ComboLevel}x" : $"{ComboHits} hits", new Rect( crosshair.x - 150, crosshair.y + 60, 300, 30 ) );
	}
}

/// <summary>A ring that spreads over the ground from where a weapon hit it.</summary>
public sealed class SlamWave : Component
{
	const float Lifetime = 0.4f;
	const int Points = 48;

	public float Radius { get; set; }

	TimeSince _age;
	LineRenderer _line;

	protected override void OnEnabled()
	{
		_age = 0;
		_line = AddComponent<LineRenderer>();
		_line.UseVectorPoints = true;
		_line.Additive = true;
		_line.Opaque = false;
		_line.CastShadows = false;
		_line.Face = SceneLineObject.FaceMode.Camera;
	}

	protected override void OnUpdate()
	{
		float part = _age / Lifetime;
		if ( part >= 1 )
		{
			GameObject.Destroy();
			return;
		}
		float radius = Radius * (1 - (1 - part) * (1 - part));
		_line.VectorPoints = Enumerable.Range( 0, Points + 1 ).Select( i => WorldPosition + Rotation.FromYaw( i * 360f / Points ).Forward * radius ).ToList();
		_line.Color = new Color( 0.6f, 0.85f, 1 ) * (1 - part);
		_line.Width = MathX.Lerp( 14, 2, part );
	}
}
