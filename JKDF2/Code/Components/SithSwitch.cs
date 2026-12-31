using System;

namespace SithEngine;

[Title( "Sith Switch" )]
[Category( "Sith Engine" )]
[Icon( "toggle_on" )]
[Library( "sith_switch" )]
public sealed class SithSwitch : Component, Component.IPressable
{
	[Property] public List<SithDoor> TargetDoors { get; set; } = [];
	[Property] public List<SithElevator> TargetElevators { get; set; } = [];
	[Property] public string PressSoundUrl { get; set; }

	private SoundFile _pressSound;

	protected override void OnStart()
	{
		if ( !string.IsNullOrWhiteSpace( PressSoundUrl ) )
			_pressSound = SoundFile.Load( PressSoundUrl );
	}

	public bool Press( Component.IPressable.Event e )
	{
		SithMount.PlaySoundAtPosition( _pressSound, WorldPosition );

		foreach ( var door in TargetDoors )
		{
			if ( door.IsValid() )
				door.TriggerGroup();
		}

		foreach ( var elev in TargetElevators )
		{
			if ( elev.IsValid() )
				elev.Activate();
		}

		return true;
	}
}
