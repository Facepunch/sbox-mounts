using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Prey.Maps;

/// <summary>A keypad, a card reader, a button or a terminal that opens doors. Nobody needs to know a code here, or to have a card.</summary>
[Title( "Talos I Door Control" ), Category( "Prey" ), Icon( "dialpad" ), Hide]
public sealed class StationSwitch : Component, Component.IPressable
{
	internal readonly List<StationDoor> Doors = new();
	internal StationWorld World;
	internal string Title;

	/// <summary>How big it is.</summary>
	internal BBox Around;

	/// <summary>All they're heard to do.</summary>
	internal static readonly string[] Heard = { "Play_Keypad_Unlock", "Play_Keypad_Lock", "Play_Button_Select" };

	IEnumerable<StationDoor> Working => Doors.Where( x => x.IsValid() && x.Works );

	bool IPressable.CanPress( IPressable.Event e ) => World.IsHere && Working.Any() && !Working.Any( x => x.OnItsWay );

	bool IPressable.Press( IPressable.Event e )
	{
		var its = Working.ToArray();
		bool wide = its.Any( x => !x.IsOpen );
		foreach ( var door in its )
			door.Work( wide );
		if ( its.Length > 0 )
			TyphonSpot.Leave( Scene, WorldTransform.PointToWorld( Around.Center ), new[] { Heard[Title is not ("Keypad" or "Card reader") ? 2 : wide ? 0 : 1] } );
		return its.Length > 0;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
	{
		if ( !World.IsHere || Working.FirstOrDefault() is not { } first )
			return null;
		if ( first.OnItsWay )
			return new IPressable.Tooltip( $"{(first.IsOpen ? "Extending" : "Retracting")} {first.Title.ToLowerInvariant()}", "desktop_windows", Title, false );
		return new IPressable.Tooltip( $"{(Working.Any( x => !x.IsOpen ), first.Carries) switch { (true, true) => "Extend", (false, true) => "Retract", (true, false) => "Open", _ => "Close" }} {first.Title.ToLowerInvariant()}", Title switch { "Button" => "radio_button_checked", "Keypad" => "dialpad", "Card reader" => "credit_card", _ => "desktop_windows" }, Title );
	}

	protected override void OnEnabled()
	{
		// It's in front of the thing itself, which is part of the area
		var box = AddComponent<BoxCollider>();
		box.Center = Around.Center;
		box.Scale = Around.Size + 3;
		box.IsTrigger = box.Static = true;
	}

	protected override void OnDisabled()
	{
		foreach ( var box in GetComponents<BoxCollider>( true ).ToArray() )
			box.Destroy();
	}
}
