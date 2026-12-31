using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

internal abstract class LitScene : SceneLoader<GameMount>
{
	internal SurfaceLight Light { get; private set; }

	protected void InstallLight( GameObject world, SurfaceLight.Builder source )
	{
		var light = source.Finish();
		world.AddComponent<MapLoadout>();
		world.AddComponent<AmbientLight>().Color = Color.White;
		if ( light.Count != 0 ) world.AddComponent<CharacterLight>().SourcePath = Path;
		Light = light;
	}

	protected sealed override void OnSceneUnloaded()
	{
		Light = null;
		ReleaseScene();
	}

	protected abstract void ReleaseScene();
}

// Only the local render object is modulated. Never write replicated
// renderer tints, shared materials, map geometry or the PC weapon mesh.
public sealed class CharacterLight : Component
{
	[Property] public string SourcePath { get; set; }
	LitScene source;
	readonly Dictionary<SceneObject, State> owned = new();
	readonly List<SceneObject> expired = new();
	readonly record struct State( Color Original, Color Applied, float Brightness, int Frame );
	int frame;
	readonly List<SkinnedModelRenderer> renderers = new();

	protected override void OnPreRender()
	{
		if ( Scene.IsEditor ) return;
		if ( string.IsNullOrEmpty( SourcePath ) )
		{
			source = null;
			UpdateLight( null );
			return;
		}
		if ( source?.Light == null || source.Path != SourcePath )
			source = Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( SourcePath ) as LitScene;
		UpdateLight( source?.Light );
	}

	void UpdateLight( SurfaceLight light )
	{
		frame++;
		if ( light != null )
		{
			var transform = WorldTransform;

			// Consecutive clothing and hand renderers often share their owner's position.
			SkinnedModelRenderer lastRoot = null;
			Vector3 last = default;
			float brightness = -1;
			Scene.GetAll( renderers );
			foreach ( var renderer in renderers )
			{
				if ( !renderer.Active ) continue;
				var root = renderer.BoneMergeTarget.IsValid() ? renderer.BoneMergeTarget : renderer;
				if ( root == lastRoot )
				{
					if ( brightness >= 0 ) Apply( renderer, brightness );
					continue;
				}
				lastRoot = root;
				var weapon = root.GetComponentInParent<BaseWeaponModel>();
				var player = weapon.IsValid() ? null : root.GetComponentInParent<PlayerController>();
				if ( !weapon.IsValid() && !player.IsValid() ) { brightness = -1; continue; }
				var position = weapon.IsValid() ? weapon.WorldPosition : player.WorldPosition;
				if ( brightness < 0 || last != position )
				{
					last = position;
					brightness = light.Sample( transform.PointToLocal( position ) );
				}
				Apply( renderer, brightness );
			}
			renderers.Clear();
		}

		foreach ( var (obj, state) in owned )
		{
			if ( state.Frame == frame ) continue;
			Restore( obj, state );
			expired.Add( obj );
		}
		foreach ( var obj in expired ) owned.Remove( obj );
		expired.Clear();
	}

	void Apply( SkinnedModelRenderer renderer, float brightness )
	{
		var obj = renderer.SceneObject;
		if ( !obj.IsValid() ) return;
		var current = obj.ColorTint;
		var original = current;
		if ( owned.TryGetValue( obj, out var state ) && current == state.Applied )
		{
			if ( state.Brightness == brightness )
			{
				owned[obj] = state with { Frame = frame };
				return;
			}
			original = state.Original;
		}
		var next = new Color( original.r * brightness, original.g * brightness, original.b * brightness, original.a );
		if ( current != next ) obj.ColorTint = next;
		// The engine quantizes tint on write. Compare the actual value on the next frame.
		owned[obj] = new( original, obj.ColorTint, brightness, frame );
	}

	static void Restore( SceneObject obj, State state )
	{
		if ( obj.IsValid() && obj.ColorTint == state.Applied ) obj.ColorTint = state.Original;
	}

	protected override void OnDisabled()
	{
		foreach ( var (obj, state) in owned ) Restore( obj, state );
		owned.Clear();
		source = null;
	}
}
