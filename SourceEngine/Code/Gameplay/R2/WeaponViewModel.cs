using System;

namespace Source1.R2;

/// <summary>
/// Titanfall 2's first-person gun rig. On top of the ADS and sprint pose parameters it presents the pilot parkour pose: a
/// 14 degree one-handed tilt against the wall while wallrunning, a 26 degree slide hold, jump/landing spring bob, and hiding
/// the ordinary viewmodel while mantling (the traversal rig owns the hands then).
/// </summary>
public sealed class WeaponViewModel : ViewModel
{
	const float WallTiltDegrees = 14f;
	const float SlideTiltDegrees = 26f;
	const float SpringStiffness = 150f;
	const float SpringDamping = 15f;
	const float BlendRate = 12f;

	internal float AdsFraction { get; set; }
	internal float MoveSpeed { get; set; }

	PilotViewPoseState _pose;
	bool _hasPose;
	int _lastJumpSerial;
	int _lastLandSerial;
	int _lastWallkickSerial;
	float _wallBlend;
	float _slideBlend;
	float _oneHandedBlend;
	Vector3 _bobOffset;
	Vector3 _bobVelocity;
	double _poseTime = double.NaN;
	bool _hiddenForMantle;
	bool _hasOneHandedBase;
	string _defaultIdleClip;
	string _oneHandedIdleClip;
	string _oneHandedAttackClip;
	string _rechamberClip;
	string _rechamberAdsClip;

	internal bool IsHiddenForMantle => _hiddenForMantle;
	internal bool IsWallrunOneHanded => _hasOneHandedBase && _pose.Active && _pose.IsWallrunning && !_pose.IsSliding && !_pose.IsMantling;
	internal string OneHandedIdleClip => IsWallrunOneHanded ? _oneHandedIdleClip : null;
	internal string OneHandedAttackClip => IsWallrunOneHanded ? _oneHandedAttackClip : null;

	static string FindOneHandedClip( ModelSequences sequences, string preferredName, string activity )
	{
		if ( sequences is null ) return null;
		if ( sequences.Get( preferredName ) is { Name: var named } ) return named;
		foreach ( var s in sequences.WithActivity( activity ) )
		{
			if ( s.Name.Contains( "crouch", StringComparison.OrdinalIgnoreCase )
				|| s.Name.Contains( "slid", StringComparison.OrdinalIgnoreCase ) )
				continue;
			return s.Name;
		}
		return null;
	}

	internal override AnimationPlayer CreatePlayer( ModelSequences sequences, string idle )
	{
		_defaultIdleClip = idle;
		var ads = sequences.FindActivity( "ACT_VM_ADS_IN" );
		var oneHandedAds = FindOneHandedClip( sequences, "ads_in_onehanded_seq", "ACT_VM_ONEHANDED_ADS_IN" );
		_hasOneHandedBase = !string.IsNullOrEmpty( oneHandedAds );
		return new()
		{
			DeltaBase = ads,
			DeltaBaseCrouch = sequences.FindActivity( "ACT_VM_ADS_IN", ["crouch"] ),
			DeltaBaseOneHanded = oneHandedAds,
			UseBlendGrids = ads is not null,
			UseDeltaGrids = ads is not null
		};
	}

	protected override IEnumerable<(string Name, bool Loop)> InteractionClips( ModelSequences sequences )
	{
		_oneHandedIdleClip = FindOneHandedClip( sequences, "idle_onehanded_seq", "ACT_VM_ONEHANDED_IDLE" );
		_oneHandedAttackClip = FindOneHandedClip( sequences, "attack_onehanded_seq", "ACT_VM_ONEHANDED_PRIMARYATTACK" );
		if ( !string.IsNullOrEmpty( _oneHandedIdleClip ) ) yield return (_oneHandedIdleClip, true);
		if ( !string.IsNullOrEmpty( _oneHandedAttackClip ) ) yield return (_oneHandedAttackClip, false);
		_rechamberClip = FindRechamberClip( sequences, ads: false );
		_rechamberAdsClip = FindRechamberClip( sequences, ads: true );
		if ( !string.IsNullOrEmpty( _rechamberClip ) ) yield return (_rechamberClip, false);
		if ( !string.IsNullOrEmpty( _rechamberAdsClip ) && !string.Equals( _rechamberAdsClip, _rechamberClip, StringComparison.OrdinalIgnoreCase ) )
			yield return (_rechamberAdsClip, false);
	}

	protected override string IdleInteraction( string current, bool idle, float elapsed )
	{
		if ( string.IsNullOrEmpty( _oneHandedIdleClip ) || string.IsNullOrEmpty( _defaultIdleClip ) ) return null;
		if ( IsWallrunOneHanded && string.Equals( current, _defaultIdleClip, StringComparison.OrdinalIgnoreCase ) )
			return _oneHandedIdleClip;
		if ( !IsWallrunOneHanded && string.Equals( current, _oneHandedIdleClip, StringComparison.OrdinalIgnoreCase ) )
			return _defaultIdleClip;
		return null;
	}

	internal override void UpdatePoseParameters( AnimationPlayer player )
	{
		var dt = Math.Clamp( Time.Delta, 0f, 0.05f );
		var targetOneHanded = IsWallrunOneHanded ? 1f : 0f;
		_oneHandedBlend = MathX.Lerp( _oneHandedBlend, targetOneHanded, 1f - MathF.Exp( -BlendRate * dt ) );
		player.SetLayerWeight( AnimationPlayer.DeltaBaseLayer, AdsFraction );
		player.SetLayerWeight( AnimationPlayer.DeltaBaseCrouchLayer, CrouchFraction );
		player.SetLayerWeight( AnimationPlayer.DeltaBaseOneHandedLayer, _oneHandedBlend );
		player.SetPoseParameter( "ads_blend", AdsFraction );
		player.SetPoseParameter( "velocity", MoveSpeed );
	}

	/// <summary>Feeds the pilot's current parkour pose; movement serials trigger the jump/land/wallkick springs once.</summary>
	internal void SetPilotPose( PilotViewPoseState pose )
	{
		if ( pose.Active && !_hasPose )
		{
			_hasPose = true;
			_lastJumpSerial = pose.JumpSerial;
			_lastLandSerial = pose.LandSerial;
			_lastWallkickSerial = pose.WallkickSerial;
			_pose = pose;
			return;
		}
		if ( !pose.Active )
		{
			_hasPose = false;
			_lastJumpSerial = pose.JumpSerial;
			_lastLandSerial = pose.LandSerial;
			_lastWallkickSerial = pose.WallkickSerial;
			_pose = pose;
			return;
		}
		if ( pose.JumpSerial != _lastJumpSerial )
		{
			_lastJumpSerial = pose.JumpSerial;
			if ( pose.JumpSerial != 0 ) _bobVelocity += new Vector3( 0f, 0f, pose.LastJumpWasDouble ? 20f : 12f );
		}
		if ( pose.LandSerial != _lastLandSerial )
		{
			_lastLandSerial = pose.LandSerial;
			if ( pose.LandSerial != 0 ) _bobVelocity += new Vector3( 0f, 0f, -Math.Clamp( pose.LastLandingSpeed * 0.03f, 4f, 26f ) );
		}
		if ( pose.WallkickSerial != _lastWallkickSerial )
		{
			_lastWallkickSerial = pose.WallkickSerial;
			var wallSide = pose.LastWallSide != 0 ? pose.LastWallSide : pose.WallSide;
			if ( pose.WallkickSerial != 0 ) _bobVelocity += new Vector3( 0f, wallSide == 0 ? 4f : -wallSide * 10f, 2f );
		}
		_pose = pose;
	}

	/// <summary>
	/// Computes the blended parkour viewmodel offset and roll in view space before ApplyLens, so muzzle flashes,
	/// particle anchors and lens stretching stay locked to the tilted gun. Stepped once per frame timestamp.
	/// </summary>
	internal global::Transform ComputeProceduralOffset( float aim )
	{
		var now = Time.NowDouble;
		if ( _poseTime != now )
		{
			_poseTime = now;
			var dt = Math.Clamp( Time.Delta, 0f, 0.05f );
			if ( dt > 0f )
			{
				var active = _pose.Active;
				// Retail one-handed wallrun animations already retract the left hand and cant the weapon.
				var wallTarget = active && !_pose.IsSliding && !_hasOneHandedBase
					? Math.Clamp( _pose.SignedWallrunBlend != 0f ? _pose.SignedWallrunBlend : (_pose.IsWallrunning ? _pose.WallSide : 0f), -1f, 1f )
					: 0f;
				var slideTarget = active ? Math.Clamp( _pose.SlideBlend, 0f, 1f ) : 0f;
				var blend = 1f - MathF.Exp( -BlendRate * dt );
				_wallBlend = MathX.Lerp( _wallBlend, wallTarget, blend );
				_slideBlend = MathX.Lerp( _slideBlend, slideTarget, blend );

				_bobVelocity += (-SpringStiffness * _bobOffset - SpringDamping * _bobVelocity) * dt;
				_bobOffset += _bobVelocity * dt;
				_bobOffset = new Vector3( 0f, Math.Clamp( _bobOffset.y, -3f, 3f ), Math.Clamp( _bobOffset.z, -3f, 3f ) );
			}
		}

		var suppress = 1f - Math.Clamp( aim, 0f, 1f );
		if ( suppress <= 0.001f ) return global::Transform.Zero;
		var roll = (-WallTiltDegrees * _wallBlend - SlideTiltDegrees * _slideBlend) * suppress;
		var absWall = MathF.Abs( _wallBlend );
		var localOffset = (new Vector3( 0f, 1.5f * _slideBlend, -2.1f * absWall - 2.6f * _slideBlend ) + _bobOffset) * suppress;
		var rot = MathF.Abs( roll ) > 0.001f ? Rotation.From( new Angles( 0f, 0f, roll ) ) : Rotation.Identity;
		return new global::Transform( rot * localOffset, rot );
	}

	internal static string FindRechamberClip( ModelSequences sequences, bool ads )
	{
		if ( sequences is null ) return null;
		if ( ads )
		{
			var adsClip = sequences.FindActivity( "ACT_VM_RECHAMBER", ["ads"] )
				?? sequences.Get( "rechamber_ads_seq" )?.Name
				?? sequences.Get( "ads_rechamber_seq" )?.Name
				?? sequences.Get( "ads_rechamber" )?.Name;
			if ( !string.IsNullOrEmpty( adsClip ) ) return adsClip;
		}
		return sequences.FindActivity( "ACT_VM_RECHAMBER" ) ?? sequences.Get( "rechamber_seq" )?.Name;
	}

	internal bool IsRechamberClip( string clip ) => !string.IsNullOrEmpty( clip )
		&& (string.Equals( clip, _rechamberClip, StringComparison.OrdinalIgnoreCase )
			|| string.Equals( clip, _rechamberAdsClip, StringComparison.OrdinalIgnoreCase ));

	internal bool TryPlayRechamber( bool ads )
	{
		if ( Renderer?.Model is not { } model || ModelSequences.Of( model ) is not { } sequences ) return false;
		var clip = FindRechamberClip( sequences, ads );
		if ( string.IsNullOrEmpty( clip ) ) return false;
		PlaySequence( clip );
		return true;
	}

	void UpdateMantleVisibility()
	{
		var hide = _pose.Active && _pose.IsMantling;
		if ( hide )
		{
			_hiddenForMantle = true;
			foreach ( var renderer in GetComponentsInChildren<ModelRenderer>( true ) )
				if ( renderer.IsValid() && renderer.SceneObject.IsValid() )
					renderer.SceneObject.RenderingEnabled = false;
			return;
		}
		if ( _hiddenForMantle ) RestoreMantleVisibility();
	}

	void RestoreMantleVisibility()
	{
		_hiddenForMantle = false;
		if ( GameObject.Tags.Has( "sniper_scoped" ) ) return;
		foreach ( var renderer in GetComponentsInChildren<ModelRenderer>( true ) )
			if ( renderer.IsValid() && renderer.SceneObject.IsValid() )
				renderer.SceneObject.RenderingEnabled = true;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		UpdateMantleVisibility();
	}

	protected override void OnDestroy()
	{
		RestoreMantleVisibility();
		base.OnDestroy();
	}
}