using System;

namespace EvolutionEngine;

/// <summary>Builds a prefab from one that the Sandbox game ships with, so it keeps that weapon's hands, animations and behaviour.</summary>
internal sealed class WeaponPrefabLoader( string basePrefab, Action<GameObject, WarframeMount> build ) : ResourceLoader<WarframeMount>
{
	public string Title { get; init; }
	/// <summary>Gives the title when it takes reading the game's files, which waits until the prefab loads.</summary>
	public Func<WarframeMount, string> TitleSource { get; init; }
	public string PreviewModel { get; init; }

	PrefabFile _prefab;

	protected override object Load()
	{
		var source = GameObject.GetPrefab( basePrefab ) ?? throw new InvalidOperationException( $"{Path} needs {basePrefab}, which is part of the Sandbox game" );
		var builder = new PrefabBuilder().WithName( Path );
		if ( (Title ?? TitleSource?.Invoke( Host )) is { } title )
		{
			builder.WithMetadata( "Title", title )
				.WithMetadata( "Group", Host.Title )
				.WithMetadata( "PreviewModel", PreviewModel );
		}

		using ( builder.Scope() )
		{
			// Keep gameplay callbacks dormant while assembling the prefab. Some would play a sound.
			Game.ActiveScene.Enabled = false;
			var root = source.Clone( new CloneConfig { StartEnabled = true, Transform = Transform.Zero } );
			root.BreakFromPrefab();
			build( root, Host );
		}
		return _prefab = builder.Create() ?? throw new InvalidOperationException( $"{Path}: could not create the prefab" );
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}
