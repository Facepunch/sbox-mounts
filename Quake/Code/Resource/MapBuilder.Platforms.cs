using System;

namespace Quake;

partial class MapBuilder
{
	private void AddPlatform( GameObject go, BSP.Entity entity, Quake.BSP.Model model )
	{
		var bounds = new BBox( entity.Position + model.Mins, entity.Position + model.Maxs ).Grow( 1 );
		var height = entity.GetFloat( "height" );
		if ( copperCampaign && height == 0 ) height = entity.GetFloat( "distance" );
		if ( height == 0 ) height = bounds.Size.z - 8;
		if ( !copperCampaign && height <= 0 ) return;

		var travel = Vector3.Up * height;
		if ( copperCampaign )
		{
			var top = entity.GetVector( "pos1" );
			var bottom = entity.GetVector( "pos2" );
			if ( top != Vector3.Zero || bottom != Vector3.Zero )
			{
				var shift = top - entity.Position;
				go.WorldPosition += shift;
				travel = top - bottom;
				// Copper uses the brush's original XY footprint for its automatic trigger.
				var fieldOffset = new Vector3( -entity.Position.x, -entity.Position.y, shift.z );
				bounds = new BBox( bounds.Mins + fieldOffset, bounds.Maxs + fieldOffset );
				height = travel.z;
			}
		}
		var lift = CreatePlatform( go, entity, travel, !string.IsNullOrEmpty( entity.TargetName ) );
		var field = CreatePlatformField( bounds, height, (entity.SpawnFlags & 1) != 0 );
		var control = field.GameObject.AddComponent<PlatformTrigger>();
		control.Lift = lift;
		control.Field = field;
		control.AwaitActivation = lift.StartOpen;
		if ( copperCampaign )
		{
			control.Copper = true;
			control.TopWait = entity.GetNonZeroFloat( "wait", 3 );
			if ( entity.GetString( "target" ) is { Length: > 0 } target )
				wiring.Add( () =>
				{
					if ( !platformFields.TryGetValue( target, out var trigger ) ) return;
					trigger.PlatformContact = true;
					control.Field = trigger.GetComponent<BoxCollider>();
					field.Enabled = false;
				} );
		}
		RegisterInput( entity.TargetName, control, nameof( control.Activate ) );
	}

	private PlatformLift CreatePlatform( GameObject go, BSP.Entity entity, Vector3 travel, bool startAtTop )
	{
		go.NetworkMode = NetworkMode.Object;
		var lift = go.AddComponent<PlatformLift>();
		lift.StartOpen = startAtTop;
		lift.SlideOffset = travel;
		go.WorldPosition -= lift.SlideOffset;
		var speed = entity.GetFloat( "speed" );
		lift.Speed = speed > 0 ? speed : 150;
		var sound = entity.GetInt( "sounds" );
		if ( sound is 0 or 1 or 2 )
		{
			var prefix = sound == 1 ? "plat" : "medplat";
			lift.MoveSound = BuildSoundEvent( $"sound/plats/{prefix}1.wav" );
			lift.StopSound = BuildSoundEvent( $"sound/plats/{prefix}2.wav" );
		}
		else if ( copperCampaign && sound == -1 )
		{
			if ( entity.GetString( "noise" ) is { Length: > 0 } move )
				lift.MoveSound = BuildSoundEvent( $"sound/{move}" );
			if ( entity.GetString( "noise1" ) is { Length: > 0 } stop )
				lift.StopSound = BuildSoundEvent( $"sound/{stop}" );
		}
		return lift;
	}

	private static BoxCollider CreatePlatformField( BBox bounds, float height, bool lowTrigger = false )
	{
		var size = new Vector3( MathF.Max( 1, bounds.Size.x - 50 ), MathF.Max( 1, bounds.Size.y - 50 ), lowTrigger ? 8 : MathF.Abs( height ) + 8 );
		var trigger = new GameObject( true, "Platform trigger" );
		trigger.WorldPosition = bounds.Center.WithZ( bounds.Maxs.z - MathF.Max( height, 0 ) + size.z * 0.5f );
		var field = trigger.AddComponent<BoxCollider>();
		field.IsTrigger = true;
		field.Scale = size;
		return field;
	}
}
