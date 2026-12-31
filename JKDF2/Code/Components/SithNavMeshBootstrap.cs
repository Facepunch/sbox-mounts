using System;

namespace SithEngine;

/// <summary>
/// Ensures mounted JKDF2 maps always build live NavMesh tiles from the level's PhysicsWorld,
/// overriding any pre-baked navdata from a host wrapper scene (such as sandbox.scene).
/// </summary>
[Hide]
[Library( "sith_navmesh_bootstrap" )]
public sealed class SithNavMeshBootstrap : Component
{
	private bool _startedRebuild;

	protected override void OnUpdate()
	{
		if ( _startedRebuild || !Networking.IsHost || Scene?.NavMesh is null )
			return;

		// Wait until any initial scene NavMesh load finishes so our Generate() is never cleared by Load()'s finally block.
		if ( Scene.NavMesh.IsGenerating )
			return;

		_startedRebuild = true;
		_ = RebuildNavMeshAsync();
	}

	private async Task RebuildNavMeshAsync()
	{
		try
		{
			if ( !IsValid || Scene?.NavMesh is null )
				return;

			var nav = Scene.NavMesh;
			nav.IsEnabled = true;
			nav.AgentHeight = 64f;
			nav.AgentRadius = 16f;
			nav.AgentStepSize = 18f;
			nav.AgentMaxSlope = 40f;
			nav.GenerateLinks = true;

			await nav.Generate( Scene.PhysicsWorld );
		}
		catch ( Exception e )
		{
			Log.Warning( $"SithNavMeshBootstrap: failed to generate NavMesh: {e.Message}" );
		}
	}
}
