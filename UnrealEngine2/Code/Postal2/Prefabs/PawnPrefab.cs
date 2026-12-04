using Sandbox;
using Sandbox.Animation;
using Sandbox.Mounting;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace UnrealEngine2.Postal2.Npcs;

internal sealed class PawnPrefab( string title, string model, string[] skins, string graph, string deathGraph, float health,
	float collisionRadius, float collisionHeight, float walk, float run, float scale, string idle, string head, string[] headSkins, bool stationary, string headBone, Transform headTransform, bool staticHead, string boltModel, PawnPrefab.Attachment[] boltons ) : ResourceLoader<GameMount>
{
	internal readonly record struct Attachment( string Bone, Transform Transform );

	protected override object Load()
	{
		var path = $"mount://{Host.Ident}/{model}";
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", path ).WithMetadata( "PreviewSequence", idle );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			root.Tags.Add( "npc", "removable" );
			var visual = new GameObject( root, true, "Model" ).AddComponent<SkinnedModelRenderer>();
			visual.Model = Model.Load( path );
			var bounds = visual.Model.Bounds;
			var radius = collisionRadius > 0 ? collisionRadius : System.MathF.Min( bounds.Size.x, bounds.Size.y ) * 0.5f * scale;
			var height = collisionHeight > 0 ? collisionHeight : bounds.Size.z * scale;
			// Map-scripted bosses can omit the pawn cylinder entirely.
			visual.LocalPosition = Vector3.Up * (collisionHeight > 0 ? height * 0.5f : -bounds.Mins.z * scale);
			visual.LocalScale = Vector3.One * scale;
			visual.UseAnimGraph = true;
			visual.Animation.Graph = Graph.Load( $"mount://{Host.Ident}/{graph}" );
			Base.ModelSkins.Apply( visual, Host.Ident, skins );
			if ( head is not null )
			{
				visual.CreateBoneObjects = true;
				var bone = visual.GetBoneObject( headBone );
				if ( bone is null ) return null;
				var attached = new GameObject( bone, true, "Head" ) { LocalTransform = headTransform };
				ModelRenderer face = staticHead ? attached.AddComponent<ModelRenderer>() : attached.AddComponent<SkinnedModelRenderer>();
				face.Model = Model.Load( $"mount://{Host.Ident}/{head}" );
				Base.ModelSkins.Apply( face, Host.Ident, headSkins );
			}
			if ( boltModel is not null && boltons is not null )
			{
				visual.CreateBoneObjects = true;
				var part = Model.Load( $"mount://{Host.Ident}/{boltModel}" );
				foreach ( var attachment in boltons )
				{
					if ( visual.GetBoneObject( attachment.Bone ) is not { } bone ) continue;
					var attached = new GameObject( bone, true, "Attachment" ) { LocalTransform = attachment.Transform };
					attached.AddComponent<ModelRenderer>().Model = part;
				}
			}
			if ( height >= radius * 2 )
			{
				var hull = root.AddComponent<CapsuleCollider>();
				hull.Radius = radius;
				hull.Start = Vector3.Up * radius;
				hull.End = Vector3.Up * (height - radius);
			}
			else
			{
				var hull = root.AddComponent<BoxCollider>();
				hull.Center = Vector3.Up * (height * 0.5f);
				hull.Scale = new( radius * 2, radius * 2, height );
			}
			var body = root.AddComponent<Rigidbody>();
			body.Locking = new() { Pitch = true, Roll = true };
			var agent = root.AddComponent<NavMeshAgent>();
			agent.Radius = radius;
			agent.Height = height;
			var movement = root.AddComponent<NavigationLayer>();
			movement.WalkSpeed = walk;
			movement.RunSpeed = run;
			var npc = root.AddComponent<MountedPawn>();
			npc.DisplayName = title;
			npc.Stationary = stationary;
			if ( deathGraph is not null ) npc.DeathGraph = $"mount://{Host.Ident}/{deathGraph}";
			npc.Health = health;
			npc.EyeHeight = height * 0.8f;
			npc.Renderer = visual;
		}
		return builder.Create();
	}
}
