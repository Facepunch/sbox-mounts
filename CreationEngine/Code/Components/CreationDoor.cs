namespace CreationEngine;

/// <summary>
/// A part of a door that moves.
/// </summary>
[Hide]
public sealed class CreationDoorPart : Component
{
	/// <summary>Where it is as the door opens, at even intervals.</summary>
	[Property] public List<Transform> Opening { get; set; } = [];

	/// <summary>Where it is as the door closes, at even intervals.</summary>
	[Property] public List<Transform> Closing { get; set; } = [];

	/// <summary>
	/// Move it to where it is part of the way through opening or closing.
	/// </summary>
	public void Pose( bool opening, float amount )
	{
		// However it got there, it ends up where it starts out from the next time.
		var frames = opening ? Opening : Closing;
		if ( amount >= 1 )
			(frames, amount) = (Opening, opening ? 1 : 0);
		if ( frames.Count == 0 )
			return;

		float position = amount * (frames.Count - 1);
		int index = Math.Clamp( (int)position, 0, frames.Count - 1 );
		LocalTransform = global::Transform.Lerp( frames[index], frames[Math.Min( index + 1, frames.Count - 1 )], position - index, true );
	}
}

/// <summary>
/// A door that's opened and closed by using it.
/// </summary>
[Title( "Creation Engine Door" )]
[Category( "Creation Engine" )]
public sealed class CreationDoor : Component, Component.IPressable
{
	[Property, Sync( SyncFlags.FromHost )] public bool IsOpen { get; set; }

	/// <summary>How long it takes to open and to close, in seconds.</summary>
	[Property] public float OpenTime { get; set; } = 1;
	[Property] public float CloseTime { get; set; } = 1;

	[Property] public SoundEvent OpenSound { get; set; }
	[Property] public SoundEvent CloseSound { get; set; }

	// What everyone sees of it follows from whether it's open.
	bool isShownOpen, isMoving;
	TimeSince sinceMoved;

	protected override void OnStart()
	{
		isShownOpen = IsOpen;
		Pose( 1 );
	}

	protected override void OnFixedUpdate()
	{
		if ( isShownOpen != IsOpen )
		{
			isShownOpen = IsOpen;
			isMoving = true;
			sinceMoved = 0;
			if ( !Application.IsDedicatedServer && (IsOpen ? OpenSound : CloseSound) is { } sound )
				GameObject.PlaySound( sound );
		}
		if ( !isMoving )
			return;

		float duration = IsOpen ? OpenTime : CloseTime;
		float amount = duration > 0 ? Math.Min( sinceMoved / duration, 1 ) : 1;
		isMoving = amount < 1;
		Pose( amount );
	}

	void Pose( float amount )
	{
		foreach ( var part in GetComponentsInChildren<CreationDoorPart>() )
			part.Pose( isShownOpen, amount );
	}

	/// <summary>
	/// Open it if it's closed, or else close it.
	/// </summary>
	[Rpc.Host]
	public void Toggle()
	{
		if ( !isMoving && isShownOpen == IsOpen )
			IsOpen = !IsOpen;
	}

	bool IPressable.CanPress( IPressable.Event e ) => !isMoving;

	bool IPressable.Press( IPressable.Event e )
	{
		Toggle();
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new IPressable.Tooltip( IsOpen ? "Close" : "Open", "touch_app", null );
}
