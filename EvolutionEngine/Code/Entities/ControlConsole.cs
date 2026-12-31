using System;

namespace EvolutionEngine;

/// <summary>Switches the turrets, coils and lamps around it.</summary>
[Title( "Control Console" ), Category( "Warframe" )]
public sealed class ControlConsole : Component, Component.IPressable
{
	[Property] public float Range { get; set; } = 1000;

	/// <summary>Everything in range that has a switch.</summary>
	IEnumerable<IPowered> Devices => Scene.GetAll<IPowered>().Where( x => x is Component device && device.WorldPosition.Distance( WorldPosition ) <= Range );

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
		=> new( "Control Console", "power_settings_new", Devices.Any( x => x.Powered ) ? "Cut power nearby" : "Restore power nearby" );

	bool IPressable.Press( IPressable.Event e )
	{
		Use( e.Source.GameObject );
		return true;
	}

	[Rpc.Host]
	void Use( GameObject source )
	{
		if ( !EntityEffects.UserOf( source, GameObject ).IsValid() ) return;
		var devices = Devices.ToList();
		// Decided by their state, because lamps have switches of their own and new devices may have been placed.
		bool powered = !devices.Any( x => x.Powered );
		foreach ( var device in devices ) device.Powered = powered;
		PlayUseSound();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayUseSound() => EntityEffects.PlaySound( WorldPosition, "sounds/kenney/ui/ui.button.press.sound" );
}
