using System;

namespace SithEngine;

[Title( "Sith Weapon ViewModel" )]
[Category( "Sith Engine" )]
[Hide]
public sealed class SithWeaponViewModel : BaseWeaponModel
{
	[Property] public Vector3 EyeOffset { get; set; } = new Vector3( 0f, 0f, -14.8f );
	[Property] public Vector3 FineOffset { get; set; } = Vector3.Zero;
	[Property] public float ViewModelFov { get; set; } = 90f;
	[Property] public Vector3 WaggleVec { get; set; } = new Vector3( 10f, 7f, 0f );
	[Property] public float WaggleMag { get; set; } = 350f;
	[Property] public float WalkReferenceSpeed { get; set; } = 300f;
	[Property] public string DeployClip { get; set; } = "mount";
	[Property] public string IdleClip { get; set; } = "idle";
	[Property] public string FireClip { get; set; } = "fire";
	[Property] public string DismountClip { get; set; } = "dismount";
	[Property] public Vector3 MuzzleLocalOffset { get; set; } = new Vector3( 75.84f, -6.72f, -14.8f );
	[Property] public bool Hidden { get; set; }

	private TimeUntil _returnToIdleUntil;
	private bool _waitingForIdle;
	private string _nextClipAfterReturn;
	private bool _holdingPose;
	private string _holdClip;
	private bool _pendingDeploy;
	private string _postFireClip;
	private float _waggleAngle;
	private GameObject _worldMuzzleAnchor;

	public bool IsHoldingPose => _holdingPose;

	protected override void OnStart()
	{
		if ( Renderer.IsValid() )
		{
			Renderer.UseAnimGraph = false;
			Renderer.RenderOptions.Game = false;
			Renderer.RenderOptions.Overlay = true;
			Renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}
	}

	public override void OnDeploy()
	{
		_holdingPose = false;
		_holdClip = null;
		_postFireClip = null;
		_nextClipAfterReturn = IdleClip;

		if ( !Renderer.IsValid() || !Renderer.SceneModel.IsValid() )
		{
			_pendingDeploy = true;
			return;
		}

		_pendingDeploy = false;
		if ( PlayClip( DeployClip, loop: false, out float dur ) )
		{
			_returnToIdleUntil = dur;
			_waitingForIdle = true;
		}
		else
		{
			PlayClip( IdleClip, loop: true, out _ );
			_waitingForIdle = false;
		}

		if ( DeploySound is not null )
			GameObject.PlaySound( DeploySound );
	}

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		_holdingPose = false;
		_holdClip = null;
		_postFireClip = null;
		_nextClipAfterReturn = IdleClip;
		if ( PlayClip( FireClip, loop: false, out float dur ) )
		{
			_returnToIdleUntil = dur;
			_waitingForIdle = true;
		}
	}

	public void PlayClipWithFollowup( string clipName, string followupLoopClip = null, string fallbackClip = null )
	{
		_holdingPose = false;
		_holdClip = null;
		_postFireClip = null;
		_nextClipAfterReturn = string.IsNullOrWhiteSpace( followupLoopClip ) ? IdleClip : followupLoopClip;
		if ( PlayClip( clipName, loop: false, out float dur ) ||
			(!string.IsNullOrWhiteSpace( fallbackClip ) && PlayClip( fallbackClip, loop: false, out dur )) )
		{
			_returnToIdleUntil = dur;
			_waitingForIdle = true;
		}
		else
		{
			_waitingForIdle = false;
			PlayClip( _nextClipAfterReturn, loop: true, out _ );
		}
	}

	public void PlayClipAndHold( string clipName, string holdClip )
	{
		_pendingDeploy = false;
		_postFireClip = null;
		_holdingPose = true;
		_holdClip = holdClip;
		_nextClipAfterReturn = holdClip;

		if ( PlayClip( clipName, loop: false, out float dur ) )
		{
			_returnToIdleUntil = dur;
			_waitingForIdle = true;
		}
		else
		{
			_waitingForIdle = false;
			PlayClip( holdClip, loop: true, out _ );
		}
	}

	public void SnapToHold( string holdClip )
	{
		_pendingDeploy = false;
		_postFireClip = null;
		_holdingPose = true;
		_holdClip = holdClip;
		_waitingForIdle = false;
		PlayClip( holdClip, loop: true, out _ );
	}

	public void PlayThrowAndRedraw( bool hasMoreAmmo )
	{
		_pendingDeploy = false;
		_holdingPose = false;
		_holdClip = null;
		_postFireClip = hasMoreAmmo ? DeployClip : null;
		_nextClipAfterReturn = IdleClip;

		if ( PlayClip( FireClip, loop: false, out float dur ) )
		{
			_returnToIdleUntil = dur;
			_waitingForIdle = true;
		}
		else if ( hasMoreAmmo && PlayClip( DeployClip, loop: false, out float deployDur ) )
		{
			_postFireClip = null;
			_returnToIdleUntil = deployDur;
			_waitingForIdle = true;
		}
		else
		{
			_waitingForIdle = false;
			PlayClip( IdleClip, loop: true, out _ );
		}
	}

	public void ReturnToIdle()
	{
		_pendingDeploy = false;
		_holdingPose = false;
		_holdClip = null;
		_postFireClip = null;
		_waitingForIdle = false;
		_nextClipAfterReturn = IdleClip;
		PlayClip( IdleClip, loop: true, out _ );
	}

	public void PlayDismount()
	{
		_holdingPose = false;
		_holdClip = null;
		_postFireClip = null;
		PlayClip( DismountClip, loop: false, out _ );
		_waitingForIdle = false;
	}

	protected override void OnUpdate()
	{
		if ( _pendingDeploy && Renderer.IsValid() && Renderer.SceneModel.IsValid() )
		{
			OnDeploy();
			return;
		}

		bool seqFinished = Renderer.IsValid() && Renderer.SceneModel.IsValid() && Renderer.Sequence.IsFinished;
		if ( _waitingForIdle && (seqFinished || _returnToIdleUntil) )
		{
			_waitingForIdle = false;
			if ( _holdingPose && !string.IsNullOrWhiteSpace( _holdClip ) )
			{
				PlayClip( _holdClip, loop: true, out _ );
			}
			else if ( !string.IsNullOrWhiteSpace( _postFireClip ) )
			{
				var next = _postFireClip;
				_postFireClip = null;
				if ( PlayClip( next, loop: false, out float dur ) )
				{
					_nextClipAfterReturn = IdleClip;
					_returnToIdleUntil = dur;
					_waitingForIdle = true;
				}
				else
				{
					PlayClip( IdleClip, loop: true, out _ );
				}
			}
			else
			{
				PlayClip( _nextClipAfterReturn ?? IdleClip, loop: true, out _ );
			}
		}
	}

	protected override void OnDestroy()
	{
		_worldMuzzleAnchor?.Destroy();
		_worldMuzzleAnchor = null;
		base.OnDestroy();
	}

	internal void PlaceAndProject( CameraComponent camera, in CameraView view, Vector3 playerVelocity, bool isFiring )
	{
		float speedNorm = Math.Clamp( playerVelocity.WithZ( 0f ).Length / MathF.Max( 1f, WalkReferenceSpeed ), 0f, 1f );
		var waggleRot = Rotation.Identity;

		if ( isFiring || WaggleMag <= 0f || speedNorm <= 0.02f )
		{
			_waggleAngle = 0f;
		}
		else
		{
			// JKDF2 jkPlayer_DrawPov advances waggle at ~25fps reference rate.
			float frameStep = MathF.Min( speedNorm * 0.02f * (Time.Delta / 0.04f), 0.02f * (Time.Delta / 0.04f) );
			_waggleAngle += frameStep * WaggleMag;

			float angleRad = _waggleAngle.DegreeToRadian();
			float sin = MathF.Sin( angleRad );
			float cos = -MathF.Abs( MathF.Cos( angleRad ) );
			float pitch = -cos * WaggleVec.x * speedNorm * 0.2f;
			float yaw = sin * WaggleVec.y * speedNorm * 0.2f;
			float roll = sin * WaggleVec.z * speedNorm * 0.2f;
			waggleRot = Rotation.From( pitch, yaw, roll );
		}

		// Project 4:3 JKDF2 POV perspective onto the active S&box camera FOV without a second camera.
		var rect = camera.ScreenRect;
		float aspect = rect.Height > 0f ? rect.Width / rect.Height : Screen.Aspect;
		float worldTan = MathF.Tan( view.FieldOfView.DegreeToRadian() * 0.5f );
		if ( camera.FovAxis == CameraComponent.Axis.Horizontal )
			worldTan /= MathF.Max( 0.1f, aspect );

		float lensTan = MathF.Tan( Math.Clamp( ViewModelFov, 20f, 150f ).DegreeToRadian() * 0.5f ) * 0.75f;
		float stretch = Math.Clamp( worldTan / MathF.Max( 0.05f, lensTan ), 0.35f, 2.5f );

		var localOffset = EyeOffset + FineOffset;
		var baseRot = view.Rotation * waggleRot;
		var scaleVec = new Vector3( 1f, stretch, stretch );
		var projectedLocalOffset = localOffset * scaleVec;

		WorldPosition = view.Position + baseRot * projectedLocalOffset;
		WorldRotation = baseRot;
		WorldScale = scaleVec;

		if ( Renderer.IsValid() )
			Renderer.RenderOptions.Overlay = !Hidden;

		UpdateWorldMuzzleAnchor( view.Position + baseRot * (MuzzleLocalOffset * scaleVec), baseRot );
	}

	private void UpdateWorldMuzzleAnchor( Vector3 worldPos, Rotation worldRot )
	{
		if ( !_worldMuzzleAnchor.IsValid() )
		{
			_worldMuzzleAnchor = new GameObject( GameObject.Parent, true, "SithViewModelMuzzle" )
			{
				NetworkMode = NetworkMode.Never
			};
			_worldMuzzleAnchor.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		}

		_worldMuzzleAnchor.WorldTransform = new Transform( worldPos, worldRot );
		MuzzleGameObject = _worldMuzzleAnchor;
	}

	private bool PlayClip( string clipName, bool loop, out float duration )
	{
		duration = 0.2f;
		if ( !Renderer.IsValid() || !Renderer.Enabled || !Renderer.SceneModel.IsValid() || Renderer.Model is null || string.IsNullOrWhiteSpace( clipName ) )
			return false;

		Renderer.UseAnimGraph = false;
		foreach ( var name in Renderer.Model.AnimationNames )
		{
			if ( !name.Equals( clipName, StringComparison.OrdinalIgnoreCase ) )
				continue;

			Renderer.Sequence.Name = name;
			Renderer.Sequence.Time = 0f;
			Renderer.Sequence.Looping = loop;
			Renderer.Sequence.Blending = true;
			duration = Renderer.Sequence.Duration > 0.01f ? Renderer.Sequence.Duration : 0.2f;
			return true;
		}

		return false;
	}
}
