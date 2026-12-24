using Sandbox.Rendering;

namespace CrazyTaxi;

/// <summary>A closed shape that shades what's inside it: a place's shadow, or a vehicle's. Drawn by <see cref="CrazyTaxiShadows"/>.</summary>
public sealed class CrazyTaxiShadowVolume : Component, Component.ExecuteInEditor
{
	[Property] public Model Model { get; set; }

	/// <summary>Near enough to be drawn (<see cref="CrazyTaxiSight"/>).</summary>
	public bool Seen { get; set; } = true;
}

/// <summary>
/// The game's shadows, as it draws them over the finished scene (FUN_00409C00, FUN_00498B20): every volume into the
/// stencil, then the screen darkened where the scene is inside one. An effect of the map's post process volume, whose
/// command lists are what the engine gives a view its stencil for. In the editor a map has no camera of its own: the engine
/// builds its effects as it opens and then leaves them, so there every camera is given a list that's filled each frame.
/// </summary>
public sealed class CrazyTaxiShadows : BasePostProcess<CrazyTaxiShadows>
{
	[Property] public Material Shade { get; set; }

	CommandList _editing;
	readonly HashSet<CameraComponent> _editors = new();

	public override void Render()
	{
		if ( Scene.IsEditor ) return;
		var commands = new CommandList( "Crazy Taxi shadows" );
		if ( Fill( commands ) ) InsertCommandList( commands, Stage.AfterTransparent, 0, "Crazy Taxi shadows" );
	}

	bool Fill( CommandList commands )
	{
		if ( Shade is null ) return false;
		int count = 0;
		foreach ( var v in Scene.GetAllComponents<CrazyTaxiShadowVolume>() )
		{
			if ( !v.Active || !v.Seen || v.Model is null ) continue;
			commands.DrawModel( v.Model, v.WorldTransform );
			count++;
		}
		if ( count > 0 ) commands.Blit( Shade );
		return count > 0;
	}

	protected override void OnPreRender()
	{
		if ( !Scene.IsEditor ) return;
		_editing ??= new CommandList( "Crazy Taxi shadows" );
		_editing.Reset();
		Fill( _editing );
		foreach ( var camera in Scene.GetAllComponents<CameraComponent>() )
			if ( _editors.Add( camera ) )
				camera.AddCommandList( _editing, Stage.AfterTransparent );
	}

	protected override void OnDisabled()
	{
		foreach ( var camera in _editors )
			if ( camera.IsValid() ) camera.RemoveCommandList( _editing );
		_editors.Clear();
	}
}
