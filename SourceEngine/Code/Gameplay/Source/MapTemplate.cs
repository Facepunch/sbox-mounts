using System;

namespace Source1;

/// <summary>Hammer point_template and env_entity_maker share the same spawn operation.</summary>
[Hide]
public sealed class MapTemplate : Component, IMapInput, IMapOutputs
{
	[Property] public GameObject Contents { get; set; }
	[Property] public MapTemplate Template { get; set; }
	[Property] public Doo OnSpawned { get; set; }

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) =>
		input.Equals( "ForceSpawn", StringComparison.OrdinalIgnoreCase ) ? this.Call( nameof( ForceSpawn ) ) : null;

	void IMapOutputs.Wire( Func<string, bool, Doo> output ) =>
		OnSpawned = output( "OnEntitySpawned", true );

	public void ForceSpawn()
	{
		var source = Template.IsValid() ? Template : this;
		if ( !Networking.IsHost || !source.Contents.IsValid() ) return;

		// Clone the group together so references between its members stay local.
		var root = source.Contents;
		var transform = WorldTransform;
		// A single hierarchy can be spawned directly. Removing it should leave
		// no empty container behind, especially on repeating spawners.
		if ( root.Children.Count == 1 )
		{
			root = root.Children[0];
			transform = transform.ToWorld( root.LocalTransform );
		}
		var instance = root.Clone( new CloneConfig { Transform = transform, StartEnabled = true, Name = root.Name } );
		if ( Networking.IsActive ) instance.NetworkSpawn();
		source.Spawned( instance );
		if ( source != this ) Spawned( instance );
	}

	void Spawned( GameObject instance ) => RunDoo( OnSpawned, context => context.SetArgument( "user", instance ) );
}
