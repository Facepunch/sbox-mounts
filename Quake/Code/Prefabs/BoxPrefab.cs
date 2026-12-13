namespace Quake;

internal abstract class BoxPrefab( string game, string box, string title, bool pickup = false ) : EntityPrefab( game, box, title )
{
	protected abstract bool ConfigureBox( GameObject go, string directory );

	protected override void Build( GameObject go, Model model, string path )
	{
		if ( pickup ) Host.AddPickupModel( go, model );
		else go.AddComponent<ModelRenderer>().Model = model;
		// The floor-contact hull ignores players. Keep the pickup's touch trigger on the root.
		var solid = pickup ? new GameObject( go, true, "Floor contact" ) : go;
		if ( pickup ) solid.Tags.Add( "nocollide_props" );
		var collider = solid.AddComponent<BoxCollider>();
		collider.Center = model.Bounds.Center;
		collider.Scale = model.Bounds.Size;
		if ( !ConfigureBox( go, GameDirectory ) )
		{
			go.Destroy();
		}
	}
}
