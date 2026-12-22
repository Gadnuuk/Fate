using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Cinemachine;

public class CameraSwitcher : MonoBehaviour
{

    public CharacterMove characterMove;
    public EventsCenter eventsCenter;

    [SerializeField] private CinemachineVirtualCamera fpvCamera;
    [SerializeField] private CinemachineVirtualCamera tpvCamera;
    [SerializeField] private CinemachineVirtualCamera aimCamera;

    bool isGrounded;
    bool isWeaponChange;


    /// <summary>The views <see cref="ViewChange"/> cycles through, in order.</summary>
    public enum ViewMode
    {
        FirstPerson,
        ThirdPersonRight,
        ThirdPersonLeft,
    }

    [Tooltip("The view the character starts in.")]
    [SerializeField] private ViewMode startView = ViewMode.FirstPerson;

    public ViewMode CurrentView { get; private set; }

    private Cinemachine3rdPersonFollow tpvFollow;

    bool isAim;

    bool canAimCheck()
    {
        var canAim = (isGrounded && !characterMove.standState.isSprint && !isWeaponChange);
        return canAim;
    }

    private void Awake()
    {
        tpvFollow = tpvCamera.GetCinemachineComponent<Cinemachine3rdPersonFollow>();
        SetView(startView);
    }

    private void OnEnable()
    {
        characterMove.OnGroundedValueChange += ApplyIsGround;

        eventsCenter.OnWeaponChange += ApplyIsWeaponChange;
    }

    private void OnDisable()
    {
        characterMove.OnGroundedValueChange -= ApplyIsGround;

        eventsCenter.OnWeaponChange -= ApplyIsWeaponChange;
    }

    void ApplyIsGround(bool value) => isGrounded = value;
    void ApplyIsWeaponChange(bool value) => isWeaponChange = value;



    public void AimViewChange(bool toAim)
    {
        /* if (canAimCheck())
        {

        } */
        aimCamera.Priority = toAim ? 2 : 0;
        isAim = toAim;
        characterMove.standState.walk = isAim;
    }
    /// <summary>Cycles first person -> third person right shoulder -> third person left shoulder -> first person.</summary>
    public void ViewChange()
    {
        SetView((ViewMode)(((int)CurrentView + 1) % 3));
    }

    public void SetView(ViewMode view)
    {
        CurrentView = view;

        bool firstPerson = view == ViewMode.FirstPerson;
        tpvCamera.Priority = firstPerson ? 0 : 1;
        fpvCamera.Priority = firstPerson ? 1 : 0;

        // CameraSide mirrors the shoulder offset: 1 = right shoulder, 0 = left.
        if (!firstPerson && tpvFollow != null)
            tpvFollow.CameraSide = view == ViewMode.ThirdPersonRight ? 1f : 0f;
    }

    private void Update()
    {
        /* if (isAim)
        {
            if (!canAimCheck())
            {
                aimCamera.Priority = 0;
                isAim = false;
                characterMove.standState.walk = isAim;
            }
        } */
    }
}
