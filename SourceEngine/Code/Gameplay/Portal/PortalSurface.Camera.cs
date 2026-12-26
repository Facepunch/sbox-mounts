using System;

namespace Source1.Portals;

public sealed partial class PortalSurface
{
	PlayerController _viewer;
	Vector3 _eyeOffset;
	float _roll, _rollSpeed;

	// A player's collision hull stays upright. The eye and its offset from the
	// center pass through the same transform as the scene before settling upright.
	void TransferView( PlayerController player, Vector3 center, float roll )
	{
		player.GetComponent<ViewModelMotion>()?.Reorient( ThroughRotation );

		// The eye position is cached between camera updates. Sample the eye and hull at
		// the same physics step so motion since the last frame isn't carried twice.
		var eye = player.Mode?.CalculateEyeTransform().Position ?? player.WorldPosition;
		var offset = eye - (player.WorldPosition + player.BodyBox().Center);
		Linked._eyeOffset = ThroughDirection( eye - center + _eyeOffset ) - offset;
		Linked._roll = Angles.NormalizeAngle( roll + _roll );
		Linked._rollSpeed = 0;
		Linked._viewer = player;
		_viewer = null;
		_eyeOffset = default;
		_roll = 0;
	}

	void SettleView( ref CameraView view )
	{
		view.Position += _eyeOffset;
		view.Rotation *= Rotation.FromRoll( _roll );

		var distance = _eyeOffset.Length;
		_eyeOffset = _eyeOffset.Normal * Math.Clamp( distance - Time.Delta * 100, 0, 150 );
		var target = view.Rotation.Up.z < 0.75f ? (_viewer.IsOnGround ? 240 : 120) : 60;
		_rollSpeed = _rollSpeed.Approach( target, 400 * Time.Delta );
		_roll = _roll.Approach( 0, _rollSpeed * Time.Delta );
		if ( _roll == 0 && _eyeOffset.IsNearZeroLength ) _viewer = null;
	}

	int ICameraModifier.CameraOrder => 150;

	// Redirect the eye before weapons capture their view. The eye and hull
	// center can be on opposite sides, particularly at a floor portal.
	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( camera != Scene.Camera || !IsLinked ) return;
		if ( !camera.RenderExcludeTags.Has( NestedTag ) ) camera.RenderExcludeTags.Add( NestedTag );
		if ( _viewer.IsValid() ) SettleView( ref view );
		var local = WorldTransform.PointToLocal( view.Position );
		if ( MathF.Abs( local.x ) > HalfHeight || !InHoleOutline( view.Position ) ) return;
		if ( local.x < 0 )
		{
			var player = _owned.Values.FirstOrDefault( t => t.Player.IsValid() && !t.Player.ThirdPerson )?.Player;
			if ( !player.IsValid() && local.x >= -view.ZNear )
			{
				// The eye can cross between physics steps, before the body has a contact.
				foreach ( var candidate in Scene.GetAllComponents<PlayerController>() )
				{
					if ( candidate.IsProxy || candidate.ThirdPerson || candidate.EyeTransform.Position.Distance( view.Position ) > view.ZNear ) continue;
					player = candidate;
					break;
				}
			}
			if ( !player.IsValid() ) return;
			player.GetComponent<ViewModelMotion>()?.RedirectView( ThroughRotation );
			var through = Through( view.Transform );
			view.Position = through.Position;
			view.Rotation = through.Rotation;
		}
	}
}
