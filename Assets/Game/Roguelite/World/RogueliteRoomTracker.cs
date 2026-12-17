using UnityEngine;

/// <summary>
/// Reports which corridor chamber the player is standing in, so expedition progress
/// (and the final-chamber extraction unlock) happens through actual play instead of a debug button.
/// Prototype-only: the linear corridor will be replaced by the room graph in a later milestone.
/// </summary>
public class RogueliteRoomTracker : MonoBehaviour
{
    private void Update()
    {
        var manager = RogueliteGameManager.Instance;
        if (manager == null || !manager.InRun) return;
        int room = Mathf.FloorToInt((transform.position.z + RogueliteWorldBuilder.RoomSize * 0.5f) / RogueliteWorldBuilder.RoomSize);
        manager.ReachRoom(room);
    }
}
