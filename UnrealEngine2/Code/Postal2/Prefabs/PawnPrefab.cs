using Sandbox;
using Sandbox.Animation;
using Sandbox.Mounting;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace UnrealEngine2.Postal2.Npcs;

internal sealed class PawnPrefab( string title, string model, string[] skins, string graph, string deathGraph, float health,
	float radius, float height, float walk, float run, float scale, string idle, string head, string headSkin, string headBone, Vector3 headOffset, Vector3 headScale ) : ResourceLoader<GameMount>
{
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
			// Unreal places the pawn origin at the center of its collision cylinder.
			visual.LocalPosition = Vector3.Up * (height * 0.5f);
			visual.LocalScale = Vector3.One * scale;
			visual.Model = Model.Load( path );
			visual.UseAnimGraph = true;
			visual.Animation.Graph = Graph.Load( $"mount://{Host.Ident}/{graph}" );
			Base.ModelSkins.Apply( visual, Host.Ident, skins );
			if ( head is not null )
			{
				visual.CreateBoneObjects = true;
				var bone = visual.GetBoneObject( headBone );
				if ( bone is null ) return null;
				var face = new GameObject( bone, true, "Head" ).AddComponent<SkinnedModelRenderer>();
				face.LocalPosition = headOffset;
				face.LocalRotation = Rotation.From( 0, 90, 90 );
				face.LocalScale = headScale;
				face.Model = Model.Load( $"mount://{Host.Ident}/{head}" );
				Base.ModelSkins.Apply( face, Host.Ident, [headSkin] );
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
			if ( deathGraph is not null ) npc.DeathGraph = $"mount://{Host.Ident}/{deathGraph}";
			npc.Health = health;
			npc.EyeHeight = height * 0.8f;
			npc.Renderer = visual;
		}
		return builder.Create();
	}
}
