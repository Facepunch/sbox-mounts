namespace CrueltySquad;

/// <summary>
/// Toxic_Water.gd: getting into it is a toxic crisis (set_toxic()), as a fleshrat's bite is. Only getting in: it runs its
/// course while you stay there, and climbing out and back in starts another.
/// </summary>
public sealed partial class CrueltySquadToxicWater : Component, Component.ITriggerListener
{
	/// <summary>The water this is a part of: going from one part to the next isn't getting in again.</summary>
	[Property] public string Water { get; set; }

	readonly HashSet<PlayerController> _inside = [];

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( PlayerOf( other ) is not { } player || !_inside.Add( player ) )
			return;
		foreach ( var part in Scene.GetAllComponents<CrueltySquadToxicWater>() )
		{
			if ( part != this && part.Water == Water && part._inside.Contains( player ) )
				return;
		}
		CrueltySquadToxic.Poison( player.GameObject );
	}

	void ITriggerListener.OnTriggerExit( Collider other )
	{
		if ( PlayerOf( other ) is { } player )
			_inside.Remove( player );
	}

	static PlayerController PlayerOf( Collider collider )
	{
		var player = collider.IsValid() ? collider.GameObject.Root.Components.Get<PlayerController>( FindMode.EverythingInSelfAndDescendants ) : null;
		return player.IsValid() && !player.IsProxy ? player : null;
	}
}
