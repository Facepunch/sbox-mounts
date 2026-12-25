namespace Source1.L4d;

/// <summary>
/// Picks an infected's model on the host, before its spawn goes out so every client sees the same, from those of
/// <see cref="ModelChoices"/> its mount has: the second game's list names models only some installs ship.
/// </summary>
[Title( "L4D Infected Model" )]
[Category( "Left 4 Dead" )]
public sealed class InfectedModel : Component, Component.INetworkSpawn
{
	/// <summary>Models to spawn as, relative to the model's mount.</summary>
	[Property] public List<string> ModelChoices { get; set; } = [];

	[Property] public float Chance { get; set; } = 1;
	bool _chosen;

	void INetworkSpawn.OnNetworkSpawn( Connection owner )
	{
		if ( Networking.IsHost ) Choose();
	}

	// Not network spawned: choose before the NPC's own start does
	protected override void OnStart()
	{
		if ( Networking.IsHost && !_chosen ) Choose();
	}

	void Choose()
	{
		_chosen = true;
		if ( Chance < 1 && Game.Random.Float( 0, 1 ) >= Chance ) return;
		if ( GetComponent<CreatureNpc>()?.Renderer?.GetComponent<MountedModel>( true ) is not { } mounted || !mounted.IsValid() ) return;
		// A mount that can't tell keeps them all
		var models = ModelChoices.Where( m => mounted.SourceMount?.GetByPath( $"mount://{mounted.MountName}/{m}.vmdl" ) is not null ).ToList();
		if ( models.Count == 0 && Chance == 1 ) models = ModelChoices;
		if ( models.Count > 0 ) mounted.SpawnModel = Game.Random.FromList( models );
	}
}
