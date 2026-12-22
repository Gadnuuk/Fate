using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class BodySlope_Handler : MonoBehaviour
{
    [SerializeField] private BodySlopeRig bodySlope;
    [SerializeField] private float maxSlopeAngle;
    [SerializeField] private float bodySlopeChangeRate = 5f;
    [SerializeField] private float valueApplyOffset = 0.01f;
    [SerializeField] private Transform playerCameraPosition;
    [SerializeField] private LayerMask collisionMask;
    public float targetAngle;
    [SerializeField] private float hitDistance;

    // Raw lean input as last given to setInput: -1 = left, 1 = right.
    private float leanInput;

    /// <param name="InputAngle">-1..1, sign inverted from the lean direction (as the slope rig expects).</param>
    public void setInput(float InputAngle)
    {
        leanInput = -InputAngle;
        targetAngle = InputAngle * maxSlopeAngle * hitDistance;
    }

    void LateUpdate()
    {
        bodySlope.slopeAngle = SmoothValue(bodySlope.slopeAngle, targetAngle, bodySlopeChangeRate);
        CheckBodyCollision();
    }

    private float SmoothValue(float inputValue, float targetvalue, float changeRateValue)
    {
        if (inputValue < targetvalue - valueApplyOffset || inputValue > targetvalue + valueApplyOffset)
        {
            inputValue = Mathf.Lerp(inputValue, targetvalue, Time.deltaTime * changeRateValue);

            return inputValue;
        }
        else
        {
            return targetvalue;
        }
    }

    private void CheckBodyCollision()
    {
        Vector3 leanEnd = playerCameraPosition.position + playerCameraPosition.right * (leanInput * 0.51f);
        Debug.DrawLine(playerCameraPosition.position, leanEnd);
        if (Physics.Linecast(playerCameraPosition.position, leanEnd, out RaycastHit raycastHit, collisionMask))
        {
            hitDistance = Mathf.Lerp(0, 1, Vector3.Distance(playerCameraPosition.position, raycastHit.point) / 0.5f);
        }
        else
        {
            hitDistance = 1;
        }
        /* if (Physics.Linecast(transform.position + Vector3.up * playerCamera.localPosition.y, transform.position + Vector3.up * playerCamera.localPosition.y + playerCamera.right * (Input.GetAxisRaw("Slope") * 0.51f), out RaycastHit raycastHit, collisionMask))
        {
            hitDistance = Mathf.Lerp(0, 1, Vector3.Distance(transform.position + Vector3.up * playerCamera.localPosition.y, raycastHit.point) / 0.5f);
            Debug.Log("hitted + " + raycastHit.transform.name);
            hit = raycastHit.transform;
        }
        else
        {
            hitDistance = 1;
        } */
    }
}
