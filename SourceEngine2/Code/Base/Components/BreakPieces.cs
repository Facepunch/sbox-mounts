using Sandbox;
using Sandbox.ModelEditor.Nodes;

namespace SourceEngine2.Base;

// Prop owns damage, sounds and destruction. Its break list contains game-relative
// model paths. Only spawn the pieces that require a mounted path here.
[Hide]
sealed class BreakPieces : Component
{
	[Property] public string[] Paths { get; set; }

	protected override void OnStart() => GetComponent<Prop>().OnPropBreak += Spawn;

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Spawn()
	{
		var prop = GetComponent<Prop>();
		if ( prop?.Model.GetData<ModelBreakPiece[]>() is not { } pieces || pieces.Length != Paths.Length ) return;
		var body = GetComponent<Rigidbody>();
		for ( int i = 0; i < pieces.Length; i++ )
		{
			var piece = pieces[i];
			if ( piece.IsClientOnly ? Application.IsDedicatedServer : !Networking.IsHost ) continue;
			if ( Paths[i] is not { } path || Model.Load( path ) is not { IsError: false } model ) continue;
			var offset = model.Attachments.GetTransform( "placementOrigin" )?.PointToLocal( piece.Offset ) ?? piece.Offset;
			var go = new GameObject( false, $"{GameObject.Name} (gib)" )
			{
				Parent = GameObject.Parent,
				WorldTransform = WorldTransform.WithPosition( WorldTransform.PointToWorld( offset ) )
			};
			if ( !string.IsNullOrEmpty( piece.CollisionTags ) ) go.Tags.Add( piece.CollisionTags.Split( ' ', System.StringSplitOptions.RemoveEmptyEntries ) );
			var gib = go.AddComponent<Gib>();
			gib.Model = model;
			gib.FadeTime = piece.FadeTime;
			gib.Tint = prop.Tint;
			if ( piece.IsClientOnly ) go.Flags |= GameObjectFlags.NotNetworked;
			else go.NetworkSpawn( true, null );
			go.Enabled = true;
			if ( body.IsValid() && go.GetComponent<Rigidbody>() is { } fragment )
			{
				fragment.Velocity = body.Velocity + body.AngularVelocity.Cross( fragment.MassCenter - body.MassCenter );
				fragment.AngularVelocity = body.AngularVelocity;
			}
		}
	}
}
