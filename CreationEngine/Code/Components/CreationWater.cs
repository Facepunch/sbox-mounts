using Sandbox.Rendering;

namespace CreationEngine;

/// <summary>
/// Gives water the looks of a form, and has it drawn by a <see cref="CreationWaterView"/> instead of with everything else.
/// </summary>
[Title( "Creation Engine Water" )]
[Category( "Creation Engine" )]
[Icon( "water" )]
[Hide]
public sealed class CreationWater : Component, Component.ExecuteInEditor, Component.DontExecuteOnServer
{
	/// <summary>The game that has the form.</summary>
	[Property] public string Mount { get; set; }

	/// <summary>The water form, or 0 if it isn't known.</summary>
	[Property] public uint Form { get; set; }

	/// <summary>What has the water, which is the one next to this if it's left out.</summary>
	[Property] public ModelRenderer Renderer { get; set; }

	/// <summary>Which body groups of the model are water, or 0 if all of it is.</summary>
	[Property] public ulong Groups { get; set; }

	/// <summary>What only has the water.</summary>
	internal ModelRenderer Surface { get; private set; }

	GameObject part;

	protected override void OnEnabled() => Refresh();

	/// <summary>Has to be called if anything about it changes.</summary>
	internal void Refresh()
	{
		if ( !Graphics.IsAvailable || (Renderer ?? GetComponent<ModelRenderer>()) is not { } renderer || !renderer.IsValid() )
			return;

		Surface = renderer;
		if ( Groups != 0 )
		{
			renderer.BodyGroups &= ~Groups;
			part ??= new GameObject( renderer.GameObject, true, "Water surface" ) { Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden };
			Surface = part.GetOrAddComponent<ModelRenderer>();
			Surface.Model = renderer.Model;
			Surface.BodyGroups = Groups;
		}

		Surface.RenderType = ModelRenderer.ShadowRenderType.Off;
		Surface.RenderOptions.Game = false;
		if ( Sandbox.Mounting.Directory.Get( Mount ) is CreationMount { IsMounted: true } host && host.LoadOrder.Waters.TryGetValue( Form, out var look ) )
			WorldMaterials.SetWater( Surface.Attributes, host, look );
		CreationWaterView.Add( this );
	}

	protected override void OnDisabled()
	{
		CreationWaterView.Remove( this );
		part?.Destroy();
		part = null;
		if ( Surface.IsValid() )
			Surface.RenderOptions.Game = true;
		if ( Groups != 0 && (Renderer ?? GetComponent<ModelRenderer>()) is { } renderer && renderer.IsValid() )
			renderer.BodyGroups |= Groups;
		Surface = null;
	}
}

/// <summary>
/// Draws all the water of a scene after what's solid, and before anything translucent, so that what floats on it or is in
/// front of it stays visible. However much water there is, all of it shares a single copy of what's behind it.
/// </summary>
[Hide]
public sealed class CreationWaterView : Component, Component.ExecuteInEditor, Component.DontExecuteOnServer
{
	const GameObjectFlags LocalFlags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;

	readonly HashSet<CreationWater> waters = [];
	readonly Dictionary<CameraComponent, View> views = [];
	readonly List<CameraComponent> cameras = [];
	readonly List<ModelRenderer> visible = [];

	/// <summary>
	/// What a camera sees of the water.
	/// </summary>
	sealed class View
	{
		public CommandList Commands { get; } = new( "Creation Engine water" );
		public List<ModelRenderer> Drawn { get; } = [];
	}

	static CreationWaterView Find( Scene scene ) => scene?.GetAllComponents<CreationWaterView>().FirstOrDefault();

	internal static void Add( CreationWater water )
	{
		if ( Find( water.Scene ) is not { } view )
		{
			using var scope = water.Scene.Push();
			view = new GameObject( true, "Water View" ) { Flags = LocalFlags }.AddComponent<CreationWaterView>();
		}
		view.waters.Add( water );
	}

	internal static void Remove( CreationWater water ) => Find( water.Scene )?.waters.Remove( water );

	protected override void OnPreRender()
	{
		cameras.Clear();
		Scene.GetAll( cameras );
		foreach ( var gone in views.Keys.Where( x => !x.IsValid() || !x.Active ).ToArray() )
			Remove( gone );
		foreach ( var camera in cameras )
			Update( camera );
	}

	void Update( CameraComponent camera )
	{
		var frustum = camera.GetFrustum();
		visible.Clear();
		foreach ( var water in waters )
		{
			if ( water.Surface is { } surface && surface.IsValid() && surface.Active && frustum.IsInside( surface.Bounds, true ) )
				visible.Add( surface );
		}

		if ( !views.TryGetValue( camera, out var view ) )
		{
			if ( visible.Count == 0 )
				return;
			views[camera] = view = new View();
			camera.AddCommandList( view.Commands, Stage.AfterSkybox );
		}
		// What's drawn can change on its own, but not which of it there is.
		if ( visible.SequenceEqual( view.Drawn ) )
			return;

		view.Drawn.Clear();
		view.Drawn.AddRange( visible );
		view.Commands.Reset();
		if ( visible.Count == 0 )
			return;
		view.Commands.Attributes.GrabFrameTexture( "WaterFrame" );
		view.Commands.Attributes.Set( "HasWaterFrame", true );
		foreach ( var surface in visible )
			view.Commands.DrawRenderer( surface );
	}

	void Remove( CameraComponent camera )
	{
		if ( views.Remove( camera, out var view ) && camera.IsValid() )
			camera.RemoveCommandList( view.Commands );
	}

	protected override void OnDisabled()
	{
		foreach ( var camera in views.Keys.ToArray() )
			Remove( camera );
	}
}
