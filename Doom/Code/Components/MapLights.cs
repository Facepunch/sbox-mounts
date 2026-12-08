using System;

namespace Doom;

/// <summary>Switchable sector lighting shared by the map's render meshes.</summary>
public sealed class MapLights : Component
{
	public sealed record Target( int Index, int Tag, int[] Neighbours, bool Animated );

	[Property] public List<int> Levels { get; set; } = [];
	[Property] public List<Target> Targets { get; set; } = [];
	[Property] public List<ModelRenderer> Surfaces { get; set; } = [];
	[Sync( SyncFlags.FromHost )] public NetDictionary<int, Vector4> Changes { get; set; } = new();

	private GpuBuffer<Vector4> buffer;
	private Vector4[] values;
	private bool dirty;

	internal bool Trigger( int tag, SectorAction action, int amount )
	{
		bool found = false;
		foreach ( var target in Targets )
		{
			if ( target.Tag != tag ) continue;
			found = true;
			int index = target.Index;
			int level = Level( index );
			if ( action == SectorAction.LightStartStrobing &&
				(target.Animated || Changes.TryGetValue( index, out var existing ) && existing.x == 2) ) continue;

			int neighbour = action == SectorAction.LightTurnOn ? 0 : level;
			foreach ( int n in target.Neighbours )
				neighbour = action == SectorAction.LightTurnOn ? Math.Max( neighbour, Level( n ) ) : Math.Min( neighbour, Level( n ) );

			if ( action == SectorAction.LightStartStrobing )
				Changes[index] = new Vector4( 2, level, neighbour == level ? 0 : neighbour, Game.Random.Int( 1, 8 ) );
			else
			{
				int brightness = action == SectorAction.LightTurnOn && amount > 0 ? amount : neighbour;
				Changes[index] = new Vector4( 1, brightness, brightness, 0 );
			}
		}
		return found;
	}

	private int Level( int index ) => Changes.TryGetValue( index, out var value ) ? (int)value.y : Levels[index];

	protected override void OnEnabled()
	{
		Changes.OnChanged += Changed;
		dirty = true;
	}

	private void Changed( NetDictionaryChangeEvent<int, Vector4> change ) => dirty = true;

	protected override void OnPreRender()
	{
		if ( !dirty || Application.IsHeadless || Levels.Count == 0 ) return;
		dirty = false;
		if ( buffer is null && Changes.Count == 0 ) return;
		values ??= new Vector4[Levels.Count];
		Array.Clear( values );
		foreach ( var (index, light) in Changes )
			values[index] = light;

		if ( buffer is null )
		{
			buffer = new( values.Length, debugName: "Sector light overrides" );
			foreach ( var renderer in Surfaces )
			{
				if ( !renderer.IsValid() ) continue;
				renderer.Attributes.Set( "SectorLights", buffer );
				renderer.Attributes.Set( "SectorLightCount", values.Length );
			}
		}
		buffer.SetData( values.AsSpan() );
	}

	protected override void OnDisabled()
	{
		Changes.OnChanged -= Changed;
		if ( buffer is null ) return;
		foreach ( var renderer in Surfaces )
		{
			if ( !renderer.IsValid() ) continue;
			renderer.Attributes.Set( "SectorLightCount", 0 );
			renderer.Attributes.Set( "SectorLights", (GpuBuffer)null );
		}
		buffer.Dispose();
		buffer = null;
	}
}
