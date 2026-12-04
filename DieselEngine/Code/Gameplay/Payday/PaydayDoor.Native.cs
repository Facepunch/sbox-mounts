using NativeDoor = Sandbox.Mapping.Door;

namespace Diesel;

public sealed partial class PaydayDoor
{
	/// <summary>
	/// Native motor outside the leaf's ancestry, preventing IPressable from bypassing the map relay.
	/// </summary>
	[Property] public NativeDoor NativeMotion { get; set; }
	[Property] public Transform NativeFrame { get; set; } = global::Transform.Zero;
	[Property] public Transform NativeRest { get; set; } = global::Transform.Zero;
	bool? nativeCommand;
	bool nativePaused;
	bool nativeHost;

	internal void ConfigureNativeMotion()
	{
		if ( !AuthoredMotion || DoorMotion.Find( ClosedPose, TargetPose, Pivot ) is not { } motion ) return;
		// The native motor clamps speed to at least one degree/unit per second.
		if ( motion.Distance < TravelTime ) return;
		var motor = new GameObject( true, "Door motion" ) { Parent = GameObject };
		NativeMotion = motor.AddComponent<NativeDoor>();
		NativeMotion.Mode = motion.Sliding ? NativeDoor.DoorMode.Sliding : NativeDoor.DoorMode.Rotating;
		NativeMotion.SlideOffset = motion.Offset;
		NativeMotion.TargetAngle = motion.Angle;
		NativeMotion.Speed = motion.Distance / Math.Max( .1f, TravelTime );
		NativeMotion.StartOpen = StartsOpen;
		NativeMotion.OpenAwayFromPlayer = false;
		NativeMotion.IsUsable = false;
		NativeFrame = motion.Frame;
		NativeRest = motion.Rest;
		// Rebase around local zero for the native motor's local-space pivot.
	}

	void ApplyNativePose( float amount )
	{
		if ( !NativeMotion.IsValid() ) return;
		NativeMotion.LocalTransform = NativeMotion.Mode == NativeDoor.DoorMode.Sliding
			? new Transform( NativeMotion.SlideOffset * amount )
			: new Transform( Vector3.Zero, Rotation.FromYaw( NativeMotion.TargetAngle * amount ) );
	}

	// Remap the endpoint-based native curve for continuous reversals and resumes.
	void StartNativeMotion()
	{
		float distance = NativeMotion.Mode == NativeDoor.DoorMode.Sliding ? NativeMotion.SlideOffset.Length : NativeMotion.TargetAngle;
		float remaining = Open ? 1 - Amount : Amount;
		NativeMotion.Speed = distance / Math.Max( .01f, TravelTime * remaining );
		NativeMotion.AnimationCurve = new Curve( new Curve.Frame( 0, Open ? Amount : 1 - Amount ), new Curve.Frame( 1, 1 ) );
		if ( Open ) { NativeMotion.Close(); NativeMotion.Open(); }
		else { NativeMotion.Open(); NativeMotion.Close(); }
		nativeCommand = Open;
	}

	void UpdateNativeMotion()
	{
		if ( !Networking.IsHost )
		{
			NativeMotion.Enabled = false;
			nativeHost = false;
			nativeCommand = null;
			Leaf.LocalTransform = Pose( Amount );
			return;
		}
		if ( !nativeHost )
		{
			nativeHost = true;
			nativePaused = false;
			// Capture the rest transform before driving a newly authoritative motor.
			NativeMotion.LocalTransform = global::Transform.Zero;
			NativeMotion.Enabled = true;
			nativeCommand = null;
			return;
		}
		if ( nativeCommand != Open )
		{
			NativeMotion.Enabled = true;
			nativePaused = false;
			StartNativeMotion();
			ApplyNativePose( Amount );
		}
		float next = NativeMotion.Mode == NativeDoor.DoorMode.Sliding
			? Vector3.Dot( NativeMotion.LocalPosition, NativeMotion.SlideOffset ) / NativeMotion.SlideOffset.LengthSquared
			: NativeMotion.LocalRotation.Angle() / NativeMotion.TargetAngle;
		if ( nativePaused )
			next = Open ? Math.Min( 1, Amount + Time.Delta / Math.Max( .1f, TravelTime ) )
				: Math.Max( 0, Amount - Time.Delta / Math.Max( .1f, TravelTime ) );
		next = Math.Clamp( next, 0, 1 );
		Blocked = MotionOccupied( next );
		if ( Blocked )
		{
			ApplyNativePose( Amount );
			NativeMotion.Enabled = false;
			nativePaused = true;
			if ( !Open ) SetOpen( true );
		}
		else if ( nativePaused )
		{
			NativeMotion.Enabled = true;
			nativePaused = false;
			StartNativeMotion();
			ApplyNativePose( Amount );
		}
		else Amount = next;
		Leaf.LocalTransform = NativeFrame.ToWorld( NativeMotion.LocalTransform ).ToWorld( NativeRest );
	}

	bool MotionOccupied( float next )
	{
		int samples = Math.Max( 1, (int)MathF.Ceiling( MathF.Abs( next - Amount ) * OpenAngle / 5 ) );
		if ( AuthoredMotion )
		{
			samples = Math.Max( samples, (int)MathF.Ceiling( MathF.Abs( next - Amount ) * ClosedPose.Rotation.Distance( TargetPose.Rotation ) / 5 ) );
			samples = Math.Max( samples, (int)MathF.Ceiling( MathF.Abs( next - Amount ) * (TargetPose.Position - ClosedPose.Position).Length / 5 ) );
		}
		if ( next == Amount ) return false;
		var actors = BlockingActors();
		if ( actors.Count == 0 ) return false;
		for ( int i = 1; i <= samples; i++ )
			if ( Occupied( Amount + (next - Amount) * i / samples, actors ) ) return true;
		return false;
	}
}
