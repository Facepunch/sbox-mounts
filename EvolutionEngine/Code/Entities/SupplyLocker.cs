using System;

namespace EvolutionEngine;

/// <summary>Gives an item when used, then needs time to restock.</summary>
[Title( "Supply Locker" ), Category( "Warframe" )]
public sealed class SupplyLocker : Component, Component.IPressable
{
	[Property] public string DisplayName { get; set; }
	/// <summary>Names of items to choose from.</summary>
	[Property] public List<string> Contents { get; set; } = [];
	[Property] public float RestockTime { get; set; } = 30;

	[Sync( SyncFlags.FromHost )] TimeUntil Restocked { get; set; }

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
		=> new( DisplayName, "inventory_2", Restocked > 0 ? $"Restocks in {MathF.Ceiling( Restocked )} s" : "Take supplies" );

	bool IPressable.Press( IPressable.Event e )
	{
		Open( e.Source.GameObject );
		return true;
	}

	[Rpc.Host]
	void Open( GameObject source )
	{
		if ( Restocked > 0 || Contents.Count == 0 || EntityEffects.UserOf( source, GameObject ) is not { } player ) return;
		Restocked = RestockTime;
		// In front of the side that the player is on. The bounds of a turned locker can reach as far as the player, so this looks for its surface.
		var eye = player.EyeTransform.Position;
		var bounds = GameObject.GetBounds();
		var trace = Scene.Trace.Ray( eye, bounds.Center.WithZ( eye.z.Clamp( bounds.Mins.z, bounds.Center.z ) ) ).IgnoreGameObjectHierarchy( player.GameObject ).Run();
		var side = trace.Hit ? trace.EndPosition : bounds.ClosestPoint( eye );
		EntityEffects.SpawnItem( Game.Random.FromList( Contents ), side + (eye - side).WithZ( 0 ).Normal * 12 );
		PlayOpenSound();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayOpenSound() => EntityEffects.PlaySound( WorldPosition, "sounds/kenney/ui/ui.button.press.sound" );
}
