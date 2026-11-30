namespace CreationEngine;

/// <summary>
/// The solid parts of something that stays in place, which are drawn along with those of others by a
/// <see cref="CreationAggregates"/>. Anything that's left without one, such as copies, is drawn by itself.
/// </summary>
[Title( "Creation Engine Fixture" )]
[Category( "Creation Engine" )]
[Icon( "foundation" )]
[Hide]
public sealed class CreationFixture : Component, Component.ExecuteInEditor
{
	/// <summary>Whether what's placed in cells from here on is drawn together.</summary>
	[ConVar( "creation_aggregates" )]
	public static bool AreMerged { get; set; } = true;

	/// <summary>The game that has the model.</summary>
	[Property] public string Mount { get; set; }

	/// <summary>The normalized path of the model's NIF.</summary>
	[Property] public string Path { get; set; }

	[Property] public BBox Bounds { get; set; }

	// What draws some of it.
	readonly List<CreationAggregates.Aggregate> aggregates = [];

	internal void SetModel( CreationMount host, string path, Model model ) => (Mount, Path, Bounds) = (host.Ident, path, model.Bounds);

	/// <summary>What draws it, or is going to.</summary>
	internal CreationAggregates Owner { get; set; }

	internal void AddAggregate( CreationAggregates.Aggregate aggregate )
	{
		if ( !aggregates.Contains( aggregate ) )
			aggregates.Add( aggregate );
	}

	internal void RemoveAggregate( CreationAggregates.Aggregate aggregate ) => aggregates.Remove( aggregate );

	void Refresh()
	{
		foreach ( var aggregate in aggregates )
			aggregate.Refresh();
	}

	protected override void OnEnabled()
	{
		Transform.OnTransformChanged += Refresh;
		Refresh();
	}

	protected override void OnDisabled()
	{
		Transform.OnTransformChanged -= Refresh;
		Refresh();
	}

	protected override void OnStart()
	{
		if ( Owner.IsValid() || Application.IsDedicatedServer || Scene.GetAllComponents<CreationAggregates>().Any( x => x.IsPending ) )
			return;

		DrawAlone();
	}

	/// <summary>Draw it apart from any others.</summary>
	void DrawAlone()
	{
		if ( (Sandbox.Mounting.Directory.Get( Mount ) as CreationMount)?.LoadModel( Path ) is not { } model )
			return;

		var renderer = GetOrAddComponent<ModelRenderer>();
		renderer.Model = model;
		renderer.BodyGroups = ulong.MaxValue;
		GetComponent<CreationWater>()?.Refresh();
	}

	protected override void DrawGizmos() => Gizmo.Hitbox.BBox( Bounds );
}
