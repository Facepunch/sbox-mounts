using Sandbox.ModelEditor.Nodes;

namespace Source1.Portal2;

partial class CoopRobot
{
	protected override GameObject CreateRagdoll()
	{
		if ( Renderer.IsValid() && Renderer.Model?.GetData<ModelBreakPiece[]>() is { Length: > 0 } )
			BreakApart( Animation.MoveVelocity );
		return null;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void BreakApart( Vector3 velocity )
	{
		if ( Application.IsDedicatedServer || !Renderer.IsValid() || Renderer.Model?.GetData<ModelBreakPiece[]>() is not { } pieces ) return;
		foreach ( var piece in pieces )
		{
			if ( !Renderer.TryGetBoneTransform( piece.PlacementBone, out var pose ) ) continue;
			var model = Model.Load( piece.Model );
			if ( !model.IsValid() || model.IsError ) continue;
			var offset = model.Attachments.GetTransform( "placementOrigin" )?.PointToLocal( piece.Offset ) ?? piece.Offset;
			var obj = new GameObject( false, model.Name ) { WorldTransform = pose.WithPosition( pose.PointToWorld( offset ) ) };
			obj.Flags |= GameObjectFlags.NotNetworked;
			obj.Tags.Add( "debris", "clientside" );
			var gib = obj.AddComponent<Gib>();
			gib.Model = model;
			gib.FadeTime = piece.FadeTime;
			gib.MaterialGroup = Renderer.MaterialGroup;
			obj.Enabled = true;
			if ( obj.GetComponent<Rigidbody>() is { } body ) body.Velocity = velocity;
		}
	}
}
