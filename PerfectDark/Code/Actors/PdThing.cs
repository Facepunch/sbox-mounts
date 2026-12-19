namespace PerfectDark;

/// <summary>
/// What a level's scripts need to know about one of its placed objects: its place in the level's
/// list (scripts name objects through tags that lead there), its three sets of flags, whether it
/// has been destroyed, and whether someone has just used it.
/// </summary>
public sealed class PdThing : Component, Component.IPressable
{
	[Property] public int Index { get; set; }
	[Property] public int Kind { get; set; }
	[Property] public int Pad { get; set; } = -1;
	[Property] public uint ObjectFlags { get; set; }
	[Property] public uint ObjectFlags2 { get; set; }
	[Property] public uint ObjectFlags3 { get; set; }
	[Property] public float Health { get; set; } = 100;

	public bool Destroyed { get; set; }

	/// <summary>Set when someone presses "use" on it; cleared when a script asks.</summary>
	public bool Activated { get; set; }

	/// <summary>"Use" on a door is the door's to answer; on anything else it is noted for the scripts.</summary>
	public bool Press( Component.IPressable.Event e )
	{
		if ( GetComponent<PdDoorMover>() is { } door ) return door.Use();
		Activated = true;
		return true;
	}

	public bool CanPress( Component.IPressable.Event e ) => !Destroyed;
}
