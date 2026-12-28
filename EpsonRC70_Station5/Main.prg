' ============================================================================
' Epson RC+ 7.0 SPEL+ Program: Station 5 C4 Infeed Robot
' Robot: C4 (6-Axis, Virtual Controller: C4 Sample)
' Connects to C# Fx3uPlcMonitor Server (TCP 18400 or Virtual Dummy201)
' MUST handshake with C# Server before any motion!
' ============================================================================

Global Boolean g_TwinConnected

Function main
    String rxCmd$
    Integer waitCnt

    If ChkNet(201) >= 0 Then
        CloseNet #201
    EndIf

    ' 1. OpenNet #201 and handshake with C# Fx3uPlcMonitor Server
    g_TwinConnected = False
    SetNet #201, "127.0.0.1", 18400, CRLF, NONE, 0
    OpenNet #201 As Client
    WaitNet #201, 5
    If TW Then
        Print "ERROR: C# Fx3uPlcMonitor Server (127.0.0.1:18400) not connected. Robot will NOT move!"
        Exit Function
    EndIf

    ' Send online handshake and verify C# Server replies HELLO:READY
    Print #201, "EPSON:ONLINE"
    waitCnt = 0
    Do While waitCnt < 50
        If ChkNet(201) > 0 Then
            Line Input #201, rxCmd$
            rxCmd$ = Trim$(rxCmd$)
            If rxCmd$ = "HELLO:READY" Then
                g_TwinConnected = True
                Exit Do
            EndIf
        EndIf
        Wait 0.1
        waitCnt = waitCnt + 1
    Loop

    If Not g_TwinConnected Then
        Print "ERROR: No HELLO:READY from C# Server. Please start Fx3uPlcMonitor first!"
        CloseNet #201
        Exit Function
    EndIf

    Print "Connected to C# Fx3uPlcMonitor Server (Handshake OK). Ready for commands."

    Motor On
    Power High
    Speed 50, 30, 30
    Accel 50, 50, 30, 30, 30, 30
    SpeedS 500, 300, 300
    AccelS 2000, 2000, 1000, 1000, 1000, 1000

    ' 2. Command Loop: wait for Fx3uPlcMonitor Server commands
    Do While ChkNet(201) >= 0
        If ChkNet(201) > 0 Then
            Line Input #201, rxCmd$
            rxCmd$ = Trim$(rxCmd$)
            If rxCmd$ <> "" And rxCmd$ <> "HELLO:READY" Then
                Print "Server Command: ", rxCmd$
                If rxCmd$ = "START_FEED" Then
                    Call RunAllInfeed
                ElseIf rxCmd$ = "FEED:RED" Then
                    Call PickAndPlace(1)
                ElseIf rxCmd$ = "FEED:SILVER" Then
                    Call PickAndPlace(2)
                ElseIf rxCmd$ = "FEED:BLUE" Then
                    Call PickAndPlace(3)
                ElseIf rxCmd$ = "STOP" Then
                    Exit Do
                EndIf
            EndIf
        EndIf
        Wait 0.1
    Loop

    Print #201, "EPSON:OFFLINE"
    CloseNet #201
    Print "Disconnected from C# Fx3uPlcMonitor Server."
Fend

Function RunAllInfeed
    Call PickAndPlace(1)
    Wait 2.0
    Call PickAndPlace(2)
    Wait 2.0
    Call PickAndPlace(3)
Fend

Function FeedRed
    Call PickAndPlace(1)
Fend

Function FeedSilver
    Call PickAndPlace(2)
Fend

Function FeedBlue
    Call PickAndPlace(3)
Fend

Function PickAndPlace(wpType As Integer)
    String cmdStr$
    String respStr$
    Real pickX, pickY, pickZ

    If Not g_TwinConnected Then
        Print "ERROR: Not connected to C# Server!"
        Exit Function
    EndIf

    Go XY(0, 400, 320, 90, 0, 180)

    Select wpType
        Case 1
            pickX = 200
            pickY = 450
            pickZ = 135
            cmdStr$ = "FEED:RED"
        Case 2
            pickX = 0
            pickY = 450
            pickZ = 135
            cmdStr$ = "FEED:SILVER"
        Case 3
            pickX = -200
            pickY = 450
            pickZ = 135
            cmdStr$ = "FEED:BLUE"
        Default
            Print "Invalid workpiece type: ", wpType
            Exit Function
    Send

    Jump3 Here -TLZ(50), XY(pickX, pickY, pickZ + 60, 90, 0, 180), XY(pickX, pickY, pickZ, 90, 0, 180)

    MemOn 1
    Wait 0.3
    Move Here -TLZ(50)

    Jump3 Here -TLZ(50), XY(340, 450, 220, 90, 0, 180), XY(340, 450, 150, 90, 0, 180)
    MemOff 1
    Wait 0.3
    Move Here -TLZ(50)

    If ChkNet(201) >= 0 Then
        Print #201, cmdStr$
        Print "Sent to C# Server: ", cmdStr$
        Line Input #201, respStr$
        Print "C# Server Reply: ", respStr$
    EndIf

    Go XY(0, 400, 320, 90, 0, 180)
Fend
