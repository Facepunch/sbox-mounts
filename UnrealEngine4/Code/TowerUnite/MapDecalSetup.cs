using System.Collections.Generic;

namespace UnrealEngine4;

/// <summary>
/// Applies decal definitions on the first frame after a mounted scene is loaded.
/// Runtime-created GameResource instances stored on components during BuildScene do not survive the scene handoff.
/// </summary>
public sealed class MapDecalSetup : Component
{
	[Property] public int SetupId { get; set; }
	bool _applied;

	protected override void OnUpdate()
	{
		if ( _applied ) return;
		_applied = true;
		if ( MapDecalStore.TryTake( SetupId, out var setup ) && setup.ColorTexture != null )
		{
			var decal = GameObject.Components.Get<Decal>();
			if ( decal != null )
			{
				var definition = new DecalDefinition();
				definition.ColorTexture = setup.ColorTexture;
				if ( setup.NormalTexture != null ) definition.NormalTexture = setup.NormalTexture;
				definition.Tint = setup.Tint;
				definition.ColorMix = 1f;
				definition.Width = 1f;
				definition.Height = 1f;
				var definitions = new List<DecalDefinition>( 1 );
				definitions.Add( definition );
				decal.Rotation = 0f;
				decal.Decals = definitions;
			}
		}
		Enabled = false;
	}
}

sealed class MapDecalStore
{
	public sealed class Entry
	{
		public Texture? ColorTexture;
		public Texture? NormalTexture;
		public Color Tint = Color.White;
	}

	static readonly Dictionary<int, Entry> Pending = [];
	static int _nextId;

	public static int Add( Texture? color, Texture? normal, Color tint )
	{
		var id = ++_nextId;
		Pending[id] = new Entry { ColorTexture = color, NormalTexture = normal, Tint = tint };
		return id;
	}

	public static bool TryTake( int id, out Entry entry ) => Pending.Remove( id, out entry! );
}
