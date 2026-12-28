using UnityEngine;

/// <summary>
/// Forwards trigger events to <see cref="FriendNPC"/>.
/// Used when the NPC has a <see cref="CharacterController"/> on the same GameObject as the trigger:
/// Unity needs a <see cref="Rigidbody"/> on one side for 3D trigger messages, but you should not
/// add Rigidbody on the same object as CharacterController. A child with a kinematic Rigidbody + trigger fixes this.
/// </summary>
[RequireComponent(typeof(Collider))]
public class FriendNPCTriggerRelay : MonoBehaviour
{
    [SerializeField] private FriendNPC owner;

    private void Reset()
    {
        owner = GetComponentInParent<FriendNPC>();
    }

    private void Awake()
    {
        if (owner == null)
            owner = GetComponentInParent<FriendNPC>();
    }

    private void OnTriggerEnter(Collider other)
    {
        owner?.NotifyTriggerEnter(other);
    }

    private void OnTriggerExit(Collider other)
    {
        owner?.NotifyTriggerExit(other);
    }
}
