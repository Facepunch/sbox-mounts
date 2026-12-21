using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2;

internal sealed class PowerupPrefab( string title, string mesh, string icon, float noticeRadius, int interval, bool attractsBystanders, bool runToDesire, float? moneyAmount, string fetchAnimalClass, float mass, bool allowMovement ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		string mount = $"mount://{Host.Ident}";
		string path = $"{mount}/models/{mesh}.vmdl";
		if ( Model.Load( path ) is not { IsError: false } model ) return null;
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			root.AddComponent<ModelRenderer>().Model = model;

			var box = root.AddComponent<BoxCollider>();
			box.Center = model.Bounds.Center;
			box.Scale = model.Bounds.Size;
			root.AddComponent<Rigidbody>().MassOverride = mass;
			PowerupPickup item;
			if ( moneyAmount is { } amount )
			{
				var money = root.AddComponent<MoneyPickup>();
				money.Amount = amount;
				money.FetchAnimalClass = fetchAnimalClass;
				item = money;
			}
			else item = root.AddComponent<FoodPickup>();
			item.DisplayName = title;
			item.NoticeRadius = noticeRadius;
			item.CanBeKicked = allowMovement;
			item.NoticeInterval = interval;
			item.AttractsBystanders = attractsBystanders;
			item.RunToDesire = runToDesire;
			if ( icon is not null ) item.DisplayIcon = Texture.Load( $"{mount}/textures/{icon}.vtex" );
		}
		return builder.Create();
	}
}
