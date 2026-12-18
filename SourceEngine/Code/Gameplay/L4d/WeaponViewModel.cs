namespace Source1.L4d;

/// <summary>Drives the authored first-person movement and aim poses.</summary>
public class WeaponViewModel : SourceViewModel
{
	protected override bool InsertEndsWithAmmo => true;
	internal override AnimationPlayer CreatePlayer( ModelSequences sequences, string idle )
		=> new() { UseBlendGrids = sequences.Get( idle )?.BlendAxes.Any( axis => axis.Parameter == "move_x" ) == true };
	protected override string ActionLayerActivity( string activity ) => LayerActivity( activity );

	internal virtual void PlayShove( ModelSequences sequences )
	{
		if ( sequences.FindActivity( "ACT_VM_MELEE" + ActivitySuffix ) is { } clip ) OnThrow( clip );
	}

	internal static string LayerActivity( string activity )
	{
		const string primary = "ACT_VM_PRIMARYATTACK";
		if ( activity?.StartsWith( "ACT_VM_" ) != true || activity.StartsWith( "ACT_VM_IDLE" ) || activity.EndsWith( "_LAYER" ) ) return null;
		return (activity == primary || activity.StartsWith( primary + "_" ) ? "ACT_VM_SHOOT" + activity[primary.Length..] : activity) + "_LAYER";
	}

	string _extend, _hold, _retract;
	BaseInventoryItem _pickup;
	TimeSince _lookingAtPickup;
	float _extendDuration;

	protected override IEnumerable<(string Name, bool Loop)> InteractionClips( ModelSequences sequences )
	{
		_extend = sequences.FindActivity( "ACT_VM_ITEMPICKUP_EXTEND" + ActivitySuffix );
		_hold = sequences.FindActivity( "ACT_VM_ITEMPICKUP_LOOP" + ActivitySuffix );
		_retract = sequences.FindActivity( "ACT_VM_ITEMPICKUP_RETRACT" + ActivitySuffix );
		if ( _extend is null || _hold is null || _retract is null )
		{
			_extend = null;
			yield break;
		}
		_extendDuration = WeaponClips.Duration( Renderer.Model, _extend );
		yield return (_extend, false);
		yield return (_hold, true);
		yield return (_retract, false);
	}

	protected override string IdleInteraction( string current, bool idle, float elapsed )
	{
		if ( _extend is null ) return null;
		var reaching = current == _extend || current == _hold;
		var target = idle || reaching ? LookedAtPickup() : null;
		if ( target != _pickup )
		{
			_pickup = target;
			_lookingAtPickup = 0;
		}
		if ( reaching )
			return !target.IsValid() ? _retract : current == _extend && elapsed >= _extendDuration ? _hold : current;
		return idle && target.IsValid() && _lookingAtPickup >= 1.4f ? _extend : null;
	}

	BaseInventoryItem LookedAtPickup()
	{
		if ( GetComponentInParent<PlayerController>() is not { } player ) return null;
		if ( player.Hovered is BaseInventoryItem hovered ) return hovered;
		// Touch pickups have no Use prompt, but the survivor still reaches for them.
		if ( player.GetComponent<BaseInventoryComponent>() is not { PickupMode: BaseInventoryComponent.PickupBehaviour.Touch } inventory ) return null;
		var ray = player.EyeTransform.ForwardRay;
		var hit = Scene.Trace.Ray( ray.Position, ray.Project( player.ReachLength ) )
			.IgnoreGameObjectHierarchy( player.GameObject ).HitTriggers().Run();
		var item = hit.GameObject?.GetComponentInParent<BaseInventoryItem>( true );
		return item.IsValid() && !item.Inventory.IsValid() && item.CanPickup( inventory ) ? item : null;
	}

	readonly JiggleBones _jiggle = new();
	float _stride;
	float _pitch;
	float? _previousYaw;

	protected override void OnUpdate()
	{
		if ( GetComponentInParent<PlayerController>() is { } owner ) UpdatePose( owner );
		base.OnUpdate();
		_jiggle.Update( Renderer );
	}

	protected override void OnDisabled()
	{
		_pickup = null;
		_jiggle.Clear();
		base.OnDisabled();
	}

	void UpdatePose( PlayerController owner )
	{
		UpdateAim( owner );
		var velocity = owner.Velocity.WithZ( 0 );
		var speed = velocity.Length;
		var walk = owner.WalkSpeed;
		var run = owner.RunSpeed;
		var target = 0f;
		if ( walk > 0 && speed >= walk * 0.75f )
		{
			target = run > walk && speed > walk ? 0.5f + 0.5f * (speed - walk) / (run - walk) : 0.5f * speed / walk;
			target = target.Clamp( 0, 1 );
			if ( velocity.Normal.Dot( owner.EyeAngles.Forward.WithZ( 0 ).Normal ) < -0.1f ) target = -target;
		}
		var rate = System.MathF.Abs( target ) < System.MathF.Abs( _stride ) ? 2 : 1;
		_stride = _stride.Approach( target, rate * Time.Delta );
		SetPoseParameter( "move_x", _stride );
	}

	void UpdateAim( PlayerController owner )
	{
		var eyes = owner.EyeAngles;
		var pitch = Angles.NormalizeAngle( eyes.pitch ) / 90f;
		// Crouching keeps the arms low when looking down. The lit Molotov retains the standing pose.
		if ( WeaponClass != "weapon_molotov" && pitch > 0 )
		{
			var standing = owner.BodyHeight - owner.EyeDistanceFromTop;
			var crouched = owner.DuckedHeight - (owner.DuckedEyeDistanceFromTop ?? (owner.EyeDistanceFromTop - (owner.HideBodyInFirstPerson ? 0 : 8)));
			var height = owner.EyePosition.Distance( owner.WorldPosition );
			if ( standing > crouched ) pitch *= 2 * ((height - crouched) / (standing - crouched)).Clamp( 0, 1 ) - 1;
		}
		_pitch = _pitch.Approach( pitch, 10 * Time.Delta );
		SetPoseParameter( "ver_aims", _pitch );

		var yawDelta = Angles.NormalizeAngle( eyes.yaw - (_previousYaw ?? eyes.yaw) );
		_previousYaw = eyes.yaw;
		SetPoseParameter( "hor_aims", (yawDelta / 90f).Clamp( -1, 1 ) );
	}
}
