using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2;

internal sealed class CatnipPrefab( string title, string tin, string dish, string lid, float radius, int interval, float speed, float lift, float spin, string puff ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		string Mesh( string name ) => $"mount://{Host.Ident}/models/{name}.vmdl";
		var model = Model.Load( Mesh( tin ) );
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title ).WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", Mesh( tin ) );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			root.AddComponent<ModelRenderer>().Model = model;
			var box = root.AddComponent<BoxCollider>();
			box.Scale = model.Bounds.Size;
			box.Center = model.Bounds.Center;
			root.AddComponent<Rigidbody>().EnhancedCcd = true;
			var item = root.AddComponent<CatnipTin>();
			item.Dish = Model.Load( Mesh( dish ) );
			item.Lid = Model.Load( Mesh( lid ) );
			item.NoticeRadius = radius;
			item.NoticeInterval = interval;
			item.LidSpeed = speed;
			item.LidLift = lift;
			item.LidSpin = spin;
			item.Puff = puff is null ? null : GameObject.GetPrefab( $"mount://{Host.Ident}/{puff}" );
		}
		return builder.Create();
	}
}
