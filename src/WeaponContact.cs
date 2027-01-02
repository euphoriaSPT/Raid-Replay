using UnityEngine;

namespace RaidReplay
{
    internal struct WeaponContact
    {
        Transform adjusted;
        Vector3 localPosition;
        Quaternion localRotation;

        // Move the entire assembly, including its sibling hand targets, before
        // MenuPlayerPoser solves the arms. Preserve the current item animation.
        internal void Apply(Transform root,Transform mesh,Vector3 position,Quaternion rotation)
        {
            localPosition=root.localPosition;
            localRotation=root.localRotation;
            adjusted=root;
            var delta=rotation*Quaternion.Inverse(mesh.rotation);
            root.SetPositionAndRotation(position+delta*(root.position-mesh.position),delta*root.rotation);
        }

        internal void Restore()
        {
            if(adjusted)
            {
                adjusted.localPosition=localPosition;
                adjusted.localRotation=localRotation;
            }
            adjusted=null;
        }
    }
}
