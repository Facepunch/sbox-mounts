using System;

namespace Source1.R5;

public enum ApexDoorStyle
{
	Hinged,
	SlideHorizontal,
	SlideVertical,
	SplitHorizontal,
	AnimatedSequence,
}

/// <summary>
/// 1:1 Apex Legends interactive door supporting ALL Apex door classes from <c>sh_doors.nut</c> and map <c>.ent</c> files:
/// - Standard single/double breakable <c>prop_door</c> (swings away from player, auto-links partner leaf, 2-kick/explosive breach)
/// - Large animated elevator/blast doors (<c>door_256x256x8_elevatorstyle02_animated.rmdl</c>, <c>ShipVaultDoor</c>)
/// - Large animated horizontal hangar/bunker doors (<c>door_canyonlands_large_01_animated.rmdl</c>)
/// - Double horizontal sliding doors (<c>explosive_hold_door_left/right</c>, <c>silo_door_left/right</c>, <c>survival_door_sliding</c>)
/// </summary>
[Title( "Apex Door" )]
[Category( "Source 1" )]
public sealed class ApexDoor : Component, Component.IPressable, Component.IDamageable
{
	[Property] public ApexDoorStyle Style { get; set; } = ApexDoorStyle.Hinged;
	[Property] public bool IsSliding { get; set; }
	[Property] public bool IsHeavyDoor { get; set; }
	[Property] public float OpenAngle { get; set; } = 95f;
	[Property] public float SlideDistance { get; set; } = 96f;
	[Property] public float SlideSign { get; set; } = 1f;
	[Property] public float Health { get; set; } = 100f;

	private Vector3 _closedPos;
	private Rotation _closedRot;
	private Vector3 _slideDir;
	private bool _initialized;
	private bool _isOpen;
	private float _openDir = 1f;
	private float _currentFrac;
	private float _targetFrac;
	private bool _animating;
	private bool _broken;
	private TimeSince _sinceToggle = 1f;
	private ApexDoor _partner;
	private SkinnedModelRenderer _skinned;
	private AnimationPlayer _animPlayer;
	private string _openClip;
	private string _closeClip;
	private string _idleClosedClip;
	private string _idleOpenClip;
	private bool _hasAnimClips;
	private bool _clipsChecked;

	// Split-leaf bone sliding state (e.g. door_256x256x8_elevatorstyle02_animated def_l_door / def_r_door)
	private int _leftBoneIdx = -1;
	private int _rightBoneIdx = -1;
	private Transform _leftBoneBind;
	private Transform _rightBoneBind;
	private BoxCollider _leftLeafCol;
	private BoxCollider _rightLeafCol;
	private Vector3 _leftColClosedCenter;
	private Vector3 _rightColClosedCenter;
	private bool _splitLeavesReady;

	protected override void OnStart()
	{
		EnsureInit();
		if ( Style == ApexDoorStyle.SplitHorizontal )
			EnsureSplitLeaves();
		TryLinkPartner();
	}

	private void EnsureSplitLeaves()
	{
		if ( _splitLeavesReady ) return;
		_skinned ??= Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
		if ( !_skinned.IsValid() || _skinned.Model is not { IsValid: true, IsError: false } mdl || !_skinned.SceneModel.IsValid() )
			return;

		var leftBone = mdl.Bones.GetBone( "def_l_door" )
			?? mdl.Bones.AllBones.FirstOrDefault( b => b.Name.Contains( "_l_", StringComparison.OrdinalIgnoreCase ) && b.Name.Contains( "door", StringComparison.OrdinalIgnoreCase ) );
		var rightBone = mdl.Bones.GetBone( "def_r_door" )
			?? mdl.Bones.AllBones.FirstOrDefault( b => b.Name.Contains( "_r_", StringComparison.OrdinalIgnoreCase ) && b.Name.Contains( "door", StringComparison.OrdinalIgnoreCase ) );
		if ( leftBone is null || rightBone is null )
			return;

		_leftBoneIdx = leftBone.Index;
		_rightBoneIdx = rightBone.Index;
		_leftBoneBind = WorldTransform.ToLocal( _skinned.SceneModel.GetBoneWorldTransform( _leftBoneIdx ) );
		_rightBoneBind = WorldTransform.ToLocal( _skinned.SceneModel.GetBoneWorldTransform( _rightBoneIdx ) );

		// Replace monolithic collider with two moving half-leaf BoxColliders so players walk right through the parted center!
		foreach ( var col in Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants ).ToList() )
		{
			if ( col.IsValid() ) col.Destroy();
		}
		var b = mdl.Bounds;
		var thickness = MathF.Max( b.Size.x, 14f );
		var halfW = MathF.Max( b.Size.y * 0.5f, 48f );
		var height = MathF.Max( b.Size.z, 128f );

		_leftLeafCol = AddComponent<BoxCollider>();
		_leftColClosedCenter = new Vector3( b.Center.x, b.Center.y + halfW * 0.5f, b.Center.z );
		_leftLeafCol.Center = _leftColClosedCenter;
		_leftLeafCol.Scale = new Vector3( thickness, halfW, height );

		_rightLeafCol = AddComponent<BoxCollider>();
		_rightColClosedCenter = new Vector3( b.Center.x, b.Center.y - halfW * 0.5f, b.Center.z );
		_rightLeafCol.Center = _rightColClosedCenter;
		_rightLeafCol.Scale = new Vector3( thickness, halfW, height );

		if ( SlideDistance <= 1f || SlideDistance > halfW * 1.15f )
			SlideDistance = halfW * 0.92f;

		_splitLeavesReady = true;
	}

	private void ApplySplitLeafPose()
	{
		if ( !_splitLeavesReady || !_skinned.IsValid() || !_skinned.SceneModel.IsValid() )
			return;
		var shift = SlideDistance * _currentFrac;
		var leftSign = _leftBoneBind.Position.y >= _rightBoneBind.Position.y ? 1f : -1f;
		var lTx = _leftBoneBind.WithPosition( _leftBoneBind.Position + new Vector3( 0f, leftSign * shift, 0f ) );
		var rTx = _rightBoneBind.WithPosition( _rightBoneBind.Position + new Vector3( 0f, -leftSign * shift, 0f ) );
		_skinned.SceneModel.SetBoneOverride( _leftBoneIdx, lTx );
		_skinned.SceneModel.SetBoneOverride( _rightBoneIdx, rTx );
		if ( _leftLeafCol.IsValid() )
			_leftLeafCol.Center = _leftColClosedCenter + new Vector3( 0f, leftSign * shift, 0f );
		if ( _rightLeafCol.IsValid() )
			_rightLeafCol.Center = _rightColClosedCenter + new Vector3( 0f, -leftSign * shift, 0f );
	}

	private void EnsureInit()
	{
		if ( _initialized ) return;
		_initialized = true;
		_closedPos = WorldPosition;
		_closedRot = WorldRotation;
		_skinned = Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();

		// Back-compat with legacy IsSliding flag
		if ( IsSliding && Style == ApexDoorStyle.Hinged )
			Style = ApexDoorStyle.SlideHorizontal;

		// Default horizontal slide axis along the door mesh's wide local axis (X vs Y).
		var bsz = GetComponent<ModelRenderer>()?.Model?.Bounds.Size ?? Vector3.Zero;
		var wideAxis = bsz.x > bsz.y + 4f ? _closedRot.Forward : _closedRot.Right;
		_slideDir = wideAxis * SlideSign;
	}

	private void EnsureAnimClips()
	{
		if ( _clipsChecked ) return;
		_skinned ??= Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
		if ( !_skinned.IsValid() || _skinned.Model is null || _skinned.Model.IsError ) return;
		_clipsChecked = true;

		if ( _skinned.Model.GetData<SourceModelSequenceData[]>() is not { Length: > 0 } )
			return;

		var seqs = ModelSequences.Of( _skinned.Model );
		_openClip = seqs.All.FirstOrDefault( s => s.Name.Contains( "open", StringComparison.OrdinalIgnoreCase )
			&& !s.Name.Contains( "idle", StringComparison.OrdinalIgnoreCase )
			&& !s.Name.Contains( "opened", StringComparison.OrdinalIgnoreCase ) )?.Name
			?? seqs.All.FirstOrDefault( s => s.Name.Contains( "open", StringComparison.OrdinalIgnoreCase ) )?.Name;
		_closeClip = seqs.All.FirstOrDefault( s => s.Name.Contains( "close", StringComparison.OrdinalIgnoreCase )
			&& !s.Name.Contains( "idle", StringComparison.OrdinalIgnoreCase )
			&& !s.Name.Contains( "closed", StringComparison.OrdinalIgnoreCase ) )?.Name
			?? seqs.All.FirstOrDefault( s => s.Name.Contains( "close", StringComparison.OrdinalIgnoreCase ) )?.Name;
		_idleClosedClip = seqs.All.FirstOrDefault( s => s.Name.Contains( "closed", StringComparison.OrdinalIgnoreCase )
			|| s.Name.Contains( "idle", StringComparison.OrdinalIgnoreCase ) )?.Name;
		_idleOpenClip = seqs.All.FirstOrDefault( s => s.Name.Contains( "opened", StringComparison.OrdinalIgnoreCase ) )?.Name;

		if ( !string.IsNullOrEmpty( _openClip ) )
		{
			_hasAnimClips = true;
			_animPlayer = new AnimationPlayer();
			var clips = new List<(string, bool)>();
			if ( !string.IsNullOrEmpty( _idleClosedClip ) ) clips.Add( (_idleClosedClip, true) );
			clips.Add( (_openClip, false) );
			if ( !string.IsNullOrEmpty( _closeClip ) ) clips.Add( (_closeClip, false) );
			if ( !string.IsNullOrEmpty( _idleOpenClip ) ) clips.Add( (_idleOpenClip, true) );
			_animPlayer.Ensure( _skinned, clips, _idleClosedClip ?? _openClip );
		}
	}

	private void TryLinkPartner()
	{
		if ( _partner.IsValid() || Style is ApexDoorStyle.SlideVertical or ApexDoorStyle.SplitHorizontal ) return;
		var maxDist = Style == ApexDoorStyle.Hinged ? 136f : 260f;
		foreach ( var other in Scene.GetAllComponents<ApexDoor>() )
		{
			if ( other == this || other.Style != Style || other._partner.IsValid() ) continue;
			var dist = other.WorldPosition.Distance( WorldPosition );
			if ( dist is > 28f and < 260f && dist < maxDist && MathF.Abs( other.WorldPosition.z - WorldPosition.z ) < 24f )
			{
				_partner = other;
				other._partner = this;
				// Ensure paired horizontal sliding doors slide straight away from each other regardless of 180° leaf mirroring.
				if ( Style == ApexDoorStyle.SlideHorizontal )
				{
					other.EnsureInit();
					var away = (WorldPosition - other.WorldPosition).WithZ( 0f );
					if ( away.LengthSquared > 1f )
					{
						_slideDir = away.Normal;
						other._slideDir = -_slideDir;
					}
				}
				break;
			}
		}
	}

	bool IPressable.CanPress( IPressable.Event e ) => !_broken && _sinceToggle > 0.25f;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
	{
		var label = Style switch
		{
			ApexDoorStyle.SlideVertical or ApexDoorStyle.SplitHorizontal => _isOpen ? "Close Blast Door [E]" : "Open Blast Door [E]",
			ApexDoorStyle.SlideHorizontal or ApexDoorStyle.AnimatedSequence => _isOpen ? "Close Sliding Door [E]" : "Open Sliding Door [E]",
			_ => _isOpen ? "Close Door [E]" : "Open Door [E]",
		};
		return new( label, _isOpen ? "door_front" : "meeting_room", null );
	}

	bool IPressable.Press( IPressable.Event e )
	{
		if ( _broken || _sinceToggle <= 0.25f ) return false;
		var actorPos = e.Source.GameObject.WorldPosition;
		Toggle( actorPos, propagatePartner: true );
		return true;
	}

	public void Toggle( Vector3 actorPos, bool propagatePartner )
	{
		EnsureInit();
		if ( Style == ApexDoorStyle.AnimatedSequence )
			EnsureAnimClips();
		else if ( Style == ApexDoorStyle.SplitHorizontal )
			EnsureSplitLeaves();
		if ( _broken ) return;

		_sinceToggle = 0;
		_isOpen = !_isOpen;
		_animating = true;

		if ( _isOpen )
		{
			if ( Style == ApexDoorStyle.Hinged )
			{
				// Swing away from the player regardless of door mesh axis or left/right hinge orientation (Apex 1:1 rule).
				var localCenter = GetComponent<ModelRenderer>()?.Model?.Bounds.Center ?? new Vector3( 0f, 24f, 0f );
				localCenter = localCenter.WithZ( 0f );
				if ( localCenter.LengthSquared < 4f )
					localCenter = new Vector3( 0f, 24f, 0f );

				var posLeaf = _closedPos + (_closedRot * Rotation.FromYaw( OpenAngle )) * localCenter;
				var negLeaf = _closedPos + (_closedRot * Rotation.FromYaw( -OpenAngle )) * localCenter;
				var actorHoriz = actorPos.WithZ( 0f );
				_openDir = (posLeaf.WithZ( 0f ) - actorHoriz).LengthSquared >= (negLeaf.WithZ( 0f ) - actorHoriz).LengthSquared ? 1f : -1f;
			}

			_targetFrac = 1f;
			if ( _hasAnimClips && !string.IsNullOrEmpty( _openClip ) )
				_animPlayer?.Play( _openClip );

			var sfx = Style switch
			{
				ApexDoorStyle.SlideVertical or ApexDoorStyle.SplitHorizontal => "Door_Metal_Vert_Open",
				ApexDoorStyle.SlideHorizontal or ApexDoorStyle.AnimatedSequence => IsHeavyDoor ? "Door_Metal_Vert_Open" : "Door_Sliding_Metal_Open",
				_ => "Door_Single_Metal_Open_Start",
			};
			ApexMilesPlayer.PlayAt( sfx, WorldPosition, 0.92f );
		}
		else
		{
			_targetFrac = 0f;
			if ( _hasAnimClips && !string.IsNullOrEmpty( _closeClip ) )
				_animPlayer?.Play( _closeClip );
			else if ( _hasAnimClips && !string.IsNullOrEmpty( _idleClosedClip ) )
				_animPlayer?.Play( _idleClosedClip );

			var sfx = Style switch
			{
				ApexDoorStyle.SlideVertical or ApexDoorStyle.SplitHorizontal => "Door_Metal_Vert_Close",
				ApexDoorStyle.SlideHorizontal or ApexDoorStyle.AnimatedSequence => IsHeavyDoor ? "Door_Metal_Vert_Close" : "Door_Sliding_Metal_Close",
				_ => "Door_Single_Metal_Close_Start",
			};
			ApexMilesPlayer.PlayAt( sfx, WorldPosition, 0.88f );
		}

		if ( propagatePartner && _partner.IsValid() && !_partner._broken && _partner._isOpen != _isOpen )
			_partner.Toggle( actorPos, propagatePartner: false );
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( _broken || IsHeavyDoor || Style != ApexDoorStyle.Hinged ) return;
		var mult = damage.Damage >= 30f ? 1.8f : 0.35f;
		Health -= damage.Damage * mult;
		if ( Health <= 0f )
		{
			BreakDoor( damage.Position );
		}
		else
		{
			ApexEffects.SpawnImpact( Scene, damage.Position == Vector3.Zero ? WorldPosition + Vector3.Up * 44f : damage.Position, WorldRotation.Forward, ApexAmmoTheme.Heavy );
			ApexMilesPlayer.PlayAt( "Door_Impact_StressCreak", WorldPosition, 0.85f );
		}
	}

	public void BreakDoor( Vector3 hitPos )
	{
		if ( _broken ) return;
		_broken = true;
		ApexEffects.SpawnExplosion( Scene, WorldPosition + Vector3.Up * 44f, new Color( 0.85f, 0.72f, 0.55f ), 85f, 0.25f );
		ApexMilesPlayer.PlayAt( "Door_Impact_Break", WorldPosition, 1.0f );
		GameObject.Destroy();
	}

	protected override void OnUpdate()
	{
		if ( !_initialized || _broken ) return;

		// Keep closed anchor synchronized if the door was moved or rotated with the Physgun / Gravity Gun!
		if ( !_isOpen && !_animating )
		{
			if ( WorldPosition.DistanceSquared( _closedPos ) > 0.25f || WorldRotation.Distance( _closedRot ) > 0.002f )
			{
				_closedPos = WorldPosition;
				_closedRot = WorldRotation;
				if ( Style == ApexDoorStyle.SlideHorizontal && !_partner.IsValid() )
				{
					var bsz = GetComponent<ModelRenderer>()?.Model?.Bounds.Size ?? Vector3.Zero;
					var wideAxis = bsz.x > bsz.y + 4f ? _closedRot.Forward : _closedRot.Right;
					_slideDir = wideAxis * SlideSign;
				}
			}
		}

		if ( Style == ApexDoorStyle.SplitHorizontal )
		{
			if ( !_splitLeavesReady )
				EnsureSplitLeaves();
			if ( _splitLeavesReady && (_animating || _currentFrac > 0.001f) )
				ApplySplitLeafPose();
		}

		if ( _hasAnimClips )
			_animPlayer?.Tick();

		if ( !_animating ) return;
		if ( MathF.Abs( _currentFrac - _targetFrac ) < 0.001f )
		{
			_animating = false;
			return;
		}

		var speed = Style switch
		{
			ApexDoorStyle.SlideVertical or ApexDoorStyle.SplitHorizontal => 2.6f,
			ApexDoorStyle.SlideHorizontal or ApexDoorStyle.AnimatedSequence => IsHeavyDoor ? 2.4f : 3.4f,
			_ => 5.5f,
		};
		_currentFrac = MathX.Lerp( _currentFrac, _targetFrac, Math.Clamp( Time.Delta * speed, 0f, 1f ) );
		if ( MathF.Abs( _currentFrac - _targetFrac ) < 0.005f )
		{
			_currentFrac = _targetFrac;
			_animating = false;
		}

		switch ( Style )
		{
			case ApexDoorStyle.Hinged:
				WorldRotation = _closedRot * Rotation.FromYaw( OpenAngle * _openDir * _currentFrac );
				break;

			case ApexDoorStyle.SlideHorizontal:
				WorldPosition = _closedPos + _slideDir * (SlideDistance * _currentFrac);
				break;

			case ApexDoorStyle.SlideVertical:
				WorldPosition = _closedPos + _closedRot.Up * (SlideDistance * _currentFrac);
				break;

			case ApexDoorStyle.SplitHorizontal:
				if ( _splitLeavesReady )
					ApplySplitLeafPose();
				else
					WorldPosition = _closedPos + _closedRot.Up * (SlideDistance * _currentFrac);
				break;

			case ApexDoorStyle.AnimatedSequence:
				// If real aseq animations play, toggle the doorway collider cleanly when >= 40% open so players pass through!
				// If the model lacks open/close clips, fall back smoothly to sliding along the door's vertical/horizontal axis.
				if ( _hasAnimClips )
				{
					var passable = _currentFrac >= 0.40f;
					foreach ( var col in Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants ) )
						if ( col.IsValid() ) col.Enabled = !passable;
				}
				else
				{
					var axis = IsHeavyDoor ? _closedRot.Up : _closedRot.Right * SlideSign;
					WorldPosition = _closedPos + axis * (SlideDistance * _currentFrac);
				}
				break;
		}
	}
}

/// <summary>Destructible Apex breachable window/glass panel.</summary>
[Title( "Apex Breachable Glass" )]
[Category( "Source 1" )]
public sealed class ApexBreachableGlass : Component, Component.IDamageable
{
	[Property] public float Health { get; set; } = 35f;
	private bool _broken;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( _broken ) return;
		Health -= damage.Damage;
		if ( Health <= 0f )
		{
			_broken = true;
			ApexEffects.SpawnExplosion( Scene, WorldPosition, new Color( 0.75f, 0.92f, 1f ), 70f, 0.18f );
			ApexMilesPlayer.PlayAt( "Glass_Break", WorldPosition, 0.95f );
			GameObject.Destroy();
		}
	}
}
