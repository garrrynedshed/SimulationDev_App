# Year 5 ED block inventory

Baseline inputs are listed for all blocks. The fitted ambulance and evening relief pages identify the important changes. Where a variant differs in stored inputs, the entry names the changed fields. Consult Properties for entire embedded replay lookup tables. Resource quantities and schedules are the model assumptions.

The route duration is measured in model time and the drawn path shows where movement is visualized. An animation route does not add a second delay.

## Shared resources and patient clocks

| Block | Type | Inputs as shipped | Read what it does | Next block(s) |
| --- | --- | --- | --- | --- |
| Doctors by shift | Resource | Capacity: 0<br>Staffing schedule: 07:00-15:00 6<br>15:00-23:00 7<br>23:00-07:00 4 | Provides the hourly roster consumed by routine and urgent care.<br>Relief changes Staffing schedule. | — |
| General nurses by shift | Resource | Capacity: 2<br>Staffing schedule: 07:00-19:00 1<br>09:00-21:00 1<br>11:00-23:00 2<br>15:00-03:00 2 | Provides shared nurses for bedside care, blood draws and escorts. | — |
| Examination rooms (5) | Resource | Capacity: 5 | Provides shared capacity or scheduled staffing to requesting blocks. | — |
| ED beds (16) | Resource | Capacity: 16 | Provides shared capacity or scheduled staffing to requesting blocks. | — |
| Triage positions (2) | Resource | Capacity: 2 | Provides shared capacity or scheduled staffing to requesting blocks. | — |
| X-ray machine (1) | Resource | Capacity: 1 | Provides shared capacity or scheduled staffing to requesting blocks. | — |
| Independent patient clocks | Resource | Capacity: 10000 | Provides shared capacity or scheduled staffing to requesting blocks. | — |

## Arrival replay

| Block | Type | Inputs as shipped | Read what it does | Next block(s) |
| --- | --- | --- | --- | --- |
| Walk-in | Create | Parts arrive: Always available | Supplies the first downstream block. | Walk-in replay row |
| Walk-in replay row | Assign | Assignments: ReplayCountWalk = ReplayCountWalk+1<br>ReplaySerial = ReplayCountWalk<br>ReplayIndex = 1+MOD(ReplaySerial-1,2200) | Updates the named run variables or entity attributes. | Walk-in arrival clock |
| Walk-in arrival clock | Station | Cycle time: formula that replays 2,200 walk-in gaps per 28-day period, in seconds<br>Cycle time varies: formula<br>Changeover time varies: Fixed | Schedules the walk-in replay gaps independently of patient care. | Walk-in patient attributes |
| Walk-in patient attributes | Assign | Assignments: Arrived = TimeNow<br>Acuity = embedded replay lookup<br>StayHours = embedded replay lookup<br>Ambulance = 0<br>BloodFlag = embedded replay lookup<br>XrayFlag = embedded replay lookup<br>BedFlag = embedded replay lookup<br>Discharged = 0<br>ExternalTransfer = 0<br>Deteriorations = 0<br>NursingRounds = 0<br>WardTransfer = 0<br>EntryQueueClock = WaitingTime<br>ResultWaitStart = 0 | Updates the named run variables or entity attributes. | Walk-in arrivals |
| Walk-in arrivals | Data collection | Output file (.csv): ed-shifts-year-5-Walkarrival.csv<br>Columns: Acuity<br>Ambulance<br>BloodFlag<br>XrayFlag<br>BedFlag<br>StayHours<br>Repeats to record: all<br>CSV style: standard | Records each passing part with its repeat, time and ID.<br>Relief changes Output file (.csv). | Entrance and ticket to external waiting |
| Ambulance | Create | Parts arrive: Always available | Supplies the first downstream block. | Ambulance replay row |
| Ambulance replay row | Assign | Assignments: ReplayCountAmb = ReplayCountAmb+1<br>ReplaySerial = ReplayCountAmb<br>ReplayIndex = 1+MOD(ReplaySerial-1,256) | Updates the named run variables or entity attributes. | Ambulance arrival clock |
| Ambulance arrival clock | Station | Cycle time: formula that replays 256 ambulance gaps per 28-day period, in seconds<br>Cycle time varies: formula<br>Changeover time varies: Fixed | Schedules ambulance gaps independently of patient care.<br>Fitted changes Cycle time. | Ambulance patient attributes |
| Ambulance patient attributes | Assign | Assignments: Arrived = TimeNow<br>Acuity = embedded replay lookup<br>StayHours = embedded replay lookup<br>Ambulance = 1<br>BloodFlag = embedded replay lookup<br>XrayFlag = embedded replay lookup<br>BedFlag = embedded replay lookup<br>Discharged = 0<br>ExternalTransfer = 0<br>Deteriorations = 0<br>NursingRounds = 0<br>WardTransfer = 0<br>EntryQueueClock = WaitingTime<br>ResultWaitStart = 0 | Updates the named run variables or entity attributes. | Ambulance arrivals |
| Ambulance arrivals | Data collection | Output file (.csv): ed-shifts-year-5-Ambarrival.csv<br>Columns: Acuity<br>Ambulance<br>BloodFlag<br>XrayFlag<br>BedFlag<br>StayHours<br>Repeats to record: all<br>CSV style: standard | Records each passing part with its repeat, time and ID.<br>Relief changes Output file (.csv). | Ambulance approach and dock |

## Entrance, triage and access to examination

| Block | Type | Inputs as shipped | Read what it does | Next block(s) |
| --- | --- | --- | --- | --- |
| Entrance and ticket to external waiting | Route | Time: 25 s | Moves an entity to the next block after the configured travel time. | Offer external triage chair |
| External waiting for triage position | Seize | Resource: Triage positions (2)<br>priority: Acuity | Queues for and acquires the specified capacity.<br>Fitted changes units. | Leave external triage wait |
| External waiting to triage | Route | Time: 20 s | Moves an entity to the next block after the configured travel time. | Triage assessment |
| Triage assessment | Process | Resource: Dedicated triage nurses, 24 hours<br>Work takes: UNIFORM(300,900) s<br>Work time varies: formula<br>priority: 3 | Applies work or a delay and manages resources per the action.<br>Fitted changes Resource mode, units, preemption, interruptible. | Walk-in triage completed |
| Walk-in triage completed | Data collection | Output file (.csv): ed-shifts-year-5-triage_log.csv<br>Columns: Arrived<br>Acuity<br>Ambulance<br>Repeats to record: all<br>CSV style: standard | Records each passing part with its repeat, time and ID.<br>Relief changes Output file (.csv). | Free triage position |
| Free triage position | Release | Resource: Triage positions (2) | Returns the specified capacity held by the entity.<br>Fitted changes units. | Walk-in urgent? |
| Walk-in urgent? | Decide | Condition: Acuity <= 2 | Chooses the next branch using the configured condition. | Walk-in P1?, Triage to internal waiting |
| Ambulance approach and dock | Route | Time: 60 s | Moves an entity to the next block after the configured travel time. | Ambulance urgent? |
| Ambulance urgent? | Decide | Condition: Acuity <= 2 | Chooses the next branch using the configured condition. | Ambulance P1?, Dock to internal waiting |
| Walk-in P1? | Decide | Condition: Acuity = 1 | Chooses the next branch using the configured condition. | Triage to resuscitation, Triage to urgent beds |
| Ambulance P1? | Decide | Condition: Acuity = 1 | Chooses the next branch using the configured condition. | Dock to resuscitation, Dock to urgent beds |
| Triage to internal waiting | Route | Time: 30 s | Moves an entity to the next block after the configured travel time. | Internal waiting room |
| Dock to internal waiting | Route | Time: 85 s | Moves an entity to the next block after the configured travel time. | Internal waiting room |
| Triage to resuscitation | Route | Time: 100 s | Moves an entity to the next block after the configured travel time. | Record P1 ready at resuscitation |
| Triage to urgent beds | Route | Time: 75 s | Moves an entity to the next block after the configured travel time. | Record P2 ready at urgent bed area |
| Dock to resuscitation | Route | Time: 45 s | Moves an entity to the next block after the configured travel time. | Record P1 ready at resuscitation |
| Dock to urgent beds | Route | Time: 55 s | Moves an entity to the next block after the configured travel time. | Record P2 ready at urgent bed area |
| Internal waiting room | Data collection | Output file (.csv): ed-shifts-year-5-waiting.csv<br>Columns: Acuity<br>Repeats to record: all<br>CSV style: standard | Records each passing part with its repeat, time and ID.<br>Relief changes Output file (.csv). | Offer internal first exam chair |
| Wait for exam room | Seize | Resource: Examination rooms (5)<br>priority: Acuity | Queues for and acquires the specified capacity.<br>Fitted changes units. | Leave internal first exam wait |
| Waiting to examination | Route | Time: 35 s | Moves an entity to the next block after the configured travel time. | First examination |
| First examination | Process | Resource: Doctors by shift<br>Work takes: TRIANGULAR(600,900,1200) s<br>Work time varies: formula<br>priority: Acuity<br>startTimeAttribute: DoctorFirst<br>interruptible: yes | Applies work or a delay and manages resources per the action.<br>Fitted changes Resource mode, units, preemption. | Calculate door-to-first doctor wait |

## Examination, diagnostics and treatment decisions

| Block | Type | Inputs as shipped | Read what it does | Next block(s) |
| --- | --- | --- | --- | --- |
| Blood test required? | Decide | Condition: BloodFlag = 1 | Chooses the next branch using the configured condition. | Shared nurse blood draw, No pending laboratory result |
| Shared nurse blood draw | Process | Resource: General nurses by shift<br>Work takes: UNIFORM(240,480) s<br>Work time varies: formula<br>priority: Acuity<br>startTimeAttribute: BloodStart | Applies work or a delay and manages resources per the action.<br>Fitted changes Resource mode, units, preemption, interruptible. | Set laboratory result time |
| Set laboratory result time | Assign | Assignments: BloodEnd = TimeNow<br>LabReady = TimeNow+UNIFORM(3600,10800) | Updates the named run variables or entity attributes. | Free initial exam room |
| No pending laboratory result | Assign | Assignments: LabReady = TimeNow | Updates the named run variables or entity attributes. | Free initial exam room |
| Free initial exam room | Release | Resource: Examination rooms (5) | Returns the specified capacity held by the entity.<br>Fitted changes units. | X-ray required? |
| X-ray required? | Decide | Condition: XrayFlag = 1 | Chooses the next branch using the configured condition. | Wait for shared nurse escort, Exam to internal waiting |
| Exam to internal waiting | Route | Time: 35 s | Moves an entity to the next block after the configured travel time. | Offer internal diagnostic chair |
| Wait for shared nurse escort | Seize | Resource: General nurses by shift<br>priority: Acuity | Queues for and acquires the specified capacity.<br>Fitted changes units. | Record nurse escort start |
| Record nurse escort start | Assign | Assignments: EscortStart = TimeNow | Updates the named run variables or entity attributes. | Nurse escort to X-ray |
| Nurse escort to X-ray | Route | Time: 70 s | Moves an entity to the next block after the configured travel time. | Record nurse escort finish |
| Record nurse escort finish | Assign | Assignments: EscortEnd = TimeNow | Updates the named run variables or entity attributes. | Release escort at X-ray |
| Release escort at X-ray | Release | Resource: General nurses by shift | Returns the specified capacity held by the entity.<br>Fitted changes units. | X-ray scan, instant result |
| X-ray scan, instant result | Process | Resource: X-ray machine (1)<br>Work takes: MAX(1,NORMAL(600,120)) s<br>Work time varies: formula<br>priority: Acuity<br>startTimeAttribute: ScanStart | Applies work or a delay and manages resources per the action.<br>Fitted changes Resource mode, units, preemption, interruptible. | Record instantaneous scan result |
| Record instantaneous scan result | Assign | Assignments: ScanEnd = TimeNow | Updates the named run variables or entity attributes. | X-ray to internal waiting |
| X-ray to internal waiting | Route | Time: 45 s | Moves an entity to the next block after the configured travel time. | Offer internal diagnostic chair |
| Wait for lab and X-ray results | Process | Resource: Independent patient clocks<br>Work takes: MAX(0.001,LabReady-TimeNow) s<br>Work time varies: formula<br>priority: Acuity<br>startTimeAttribute: ResultWaitStart | Applies work or a delay and manages resources per the action.<br>Fitted changes Resource mode, units, preemption, interruptible. | Doctor analyzes available results |
| Doctor analyzes available results | Process | Resource: Doctors by shift<br>Work takes: UNIFORM(600,900) s<br>Work time varies: formula<br>priority: Acuity<br>startTimeAttribute: AnalysisStart<br>interruptible: yes | Applies work or a delay and manages resources per the action.<br>Fitted changes Resource mode, units, preemption. | Wait for diagnosis room |
| Wait for diagnosis room | Seize | Resource: Examination rooms (5)<br>priority: Acuity | Queues for and acquires the specified capacity.<br>Fitted changes units. | Leave internal diagnostic wait |
| Waiting to diagnosis room | Route | Time: 35 s | Moves an entity to the next block after the configured travel time. | Doctor gives diagnosis |
| Doctor gives diagnosis | Process | Resource: Doctors by shift<br>Work takes: MAX(1,NORMAL(780,134.16407865)) s<br>Work time varies: formula<br>priority: Acuity<br>interruptible: yes | Applies work or a delay and manages resources per the action.<br>Fitted changes Resource mode, units, preemption. | Free diagnosis room |
| Free diagnosis room | Release | Resource: Examination rooms (5) | Returns the specified capacity held by the entity.<br>Fitted changes units. | P3 requires bed? |
| P3 requires bed? | Decide | Condition: Acuity = 3 AND BedFlag = 1 | Chooses the next branch using the configured condition. | Diagnosis to internal bed waiting, Exam to public exit |
| Admitted P3 waits for ED bed | Seize | Resource: ED beds (16)<br>priority: Acuity | Queues for and acquires the specified capacity.<br>Fitted changes units. | Leave internal admitted bed wait |
| Internal waiting to ED bed | Route | Time: 55 s | Moves an entity to the next block after the configured travel time. | Set ED stay and internal transfer deadline |
| Exam to public exit | Route | Time: 55 s | Moves an entity to the next block after the configured travel time. | Mark discharged home |
| Record P1 ready at resuscitation | Assign | Assignments: UrgentReady = TimeNow | Updates the named run variables or entity attributes. | P1 requests ED bed |

## Urgent care, boarding, transfers and exits

| Block | Type | Inputs as shipped | Read what it does | Next block(s) |
| --- | --- | --- | --- | --- |
| P1 requests ED bed | Seize | Resource: ED beds (16)<br>priority: Acuity | Queues for and acquires the specified capacity.<br>Fitted changes units. | P1 first stabilization |
| P1 first stabilization | Process | Resource: Doctors by shift<br>Work takes: TRIANGULAR(0,0,3600) s<br>Work time varies: formula<br>priority: Acuity<br>units: 2<br>additionalResources: e2<br>startTimeAttribute: DoctorFirst<br>preemption: interrupt | Applies work or a delay and manages resources per the action.<br>Fitted changes Resource mode, interruptible. | Calculate door-to-first doctor wait |
| Specialized transfer needed? | Decide | Condition: UNIFORM(0,1) < 0.05 | Chooses the next branch using the configured condition. | Free ED bed for external transfer, Resuscitation to ED boarding beds |
| Resuscitation to ED boarding beds | Route | Time: 50 s | Moves an entity to the next block after the configured travel time. | Set ED stay and internal transfer deadline |
| Free ED bed for external transfer | Release | Resource: ED beds (16) | Returns the specified capacity held by the entity.<br>Fitted changes units. | Mark specialized transfer |
| Mark specialized transfer | Assign | Assignments: ExternalTransfer = 1 | Updates the named run variables or entity attributes. | Resuscitation to ambulance dock |
| Resuscitation to ambulance dock | Route | Time: 65 s | Moves an entity to the next block after the configured travel time. | Calculate first-doctor wait and LOS |
| Record P2 ready at urgent bed area | Assign | Assignments: UrgentReady = TimeNow | Updates the named run variables or entity attributes. | P2 requests ED bed |
| P2 requests ED bed | Seize | Resource: ED beds (16)<br>priority: Acuity | Queues for and acquires the specified capacity.<br>Fitted changes units. | P2 initial treatment |
| P2 initial treatment | Process | Resource: Doctors by shift<br>Work takes: MAX(1,NORMAL(1800,600)) s<br>Work time varies: formula<br>priority: Acuity<br>startTimeAttribute: DoctorFirst<br>interruptible: yes | Applies work or a delay and manages resources per the action.<br>Fitted changes Resource mode, units, preemption. | Calculate door-to-first doctor wait |
| Urgent treatment to ED boarding beds | Route | Time: 40 s | Moves an entity to the next block after the configured travel time. | Set ED stay and internal transfer deadline |
| Calculate door-to-first doctor wait | Assign | Assignments: DoctorWait = DoctorFirst-Arrived | Updates the named run variables or entity attributes. | First doctor contact recorded |
| First doctor contact recorded | Data collection | Output file (.csv): ed-shifts-year-5-attended.csv<br>Columns: Arrived<br>Acuity<br>Ambulance<br>UrgentReady<br>DoctorFirst<br>DoctorWait<br>Repeats to record: all<br>CSV style: standard | Supplies door-to-first-doctor wait measures for hourly comparison.<br>Relief changes Output file (.csv), hourlyArrival, hourlyWait. | Routine exam complete? |
| Routine exam complete? | Decide | Condition: Acuity > 2 | Chooses the next branch using the configured condition. | Blood test required?, P1 stabilization complete? |
| P1 stabilization complete? | Decide | Condition: Acuity = 1 | Chooses the next branch using the configured condition. | Specialized transfer needed?, Urgent treatment to ED boarding beds |
| Set ED stay and internal transfer deadline | Assign | Assignments: DonorIndex = MAX(1,MIN(119,ROUNDUP(UNIFORM(0,119),0)))<br>StayHours = embedded replay lookup<br>WardTransfer = StayHours >= 24<br>BedDeadline = TimeNow+IF(WardTransfer,TRIANGULAR(1800,5400,14400),StayHours*3600)<br>NextRound = TimeNow+3600<br>ClockTarget = MIN(NextRound,BedDeadline) | Updates the named run variables or entity attributes. | Board in ED bed |
| Board in ED bed | Process | Resource: Independent patient clocks<br>Work takes: MAX(0.001,ClockTarget-TimeNow) s<br>Work time varies: formula<br>priority: Acuity | Applies work or a delay and manages resources per the action.<br>Fitted changes Resource mode, units, preemption, interruptible. | ED stay or transfer deadline reached? |
| ED stay or transfer deadline reached? | Decide | Condition: TimeNow >= BedDeadline | Chooses the next branch using the configured condition. | Transfer to another ward?, Record due nursing round |
| Record due nursing round | Assign | Assignments: NursingRounds = NursingRounds+1 | Updates the named run variables or entity attributes. | Share nurse for hourly bed care |
| Share nurse for hourly bed care | Process | Resource: General nurses by shift<br>Work takes: UNIFORM(300,900) s<br>Work time varies: formula<br>priority: Acuity | Applies work or a delay and manages resources per the action.<br>Fitted changes Resource mode, units, preemption, interruptible. | P1 deterioration at hourly review? |
| P1 deterioration at hourly review? | Decide | Condition: Acuity=1 AND TimeNow<BedDeadline AND UNIFORM(0,1)<0.2 | Chooses the next branch using the configured condition. | Record restabilization, Schedule next bedside review |
| Record restabilization | Assign | Assignments: Deteriorations = Deteriorations+1 | Updates the named run variables or entity attributes. | P1 repeat stabilization |
| P1 repeat stabilization | Process | Resource: Doctors by shift<br>Work takes: TRIANGULAR(0,0,3600) s<br>Work time varies: formula<br>priority: Acuity<br>units: 2<br>additionalResources: e2<br>preemption: interrupt | Applies work or a delay and manages resources per the action.<br>Fitted changes Resource mode, interruptible. | Schedule next bedside review |
| Schedule next bedside review | Assign | Assignments: NextRound = NextRound+3600<br>ClockTarget = MIN(NextRound,BedDeadline) | Updates the named run variables or entity attributes. | Board in ED bed |
| Transfer to another ward? | Decide | Condition: WardTransfer | Chooses the next branch using the configured condition. | ED bed to internal ward transfer, ED bed to public exit |
| ED bed to internal ward transfer | Route | Time: 60 s | Moves an entity to the next block after the configured travel time. | Free transferred patient's ED bed |
| Free transferred patient's ED bed | Release | Resource: ED beds (16) | Returns the specified capacity held by the entity.<br>Fitted changes units. | Calculate first-doctor wait and LOS |
| ED bed to public exit | Route | Time: 55 s | Moves an entity to the next block after the configured travel time. | Free discharged patient's ED bed |
| Free discharged patient's ED bed | Release | Resource: ED beds (16) | Returns the specified capacity held by the entity.<br>Fitted changes units. | Mark discharged home |
| Mark discharged home | Assign | Assignments: Discharged = 1<br>WardTransfer = 0 | Updates the named run variables or entity attributes. | Calculate first-doctor wait and LOS |
| Calculate first-doctor wait and LOS | Assign | Assignments: DoctorWait = DoctorFirst-Arrived<br>LOS = TimeNow-Arrived<br>EDQueueWait = WaitingTime-EntryQueueClock<br>EDSystemWait = EDQueueWait + IF(ResultWaitStart > 0, MAX(0, LabReady-ResultWaitStart), 0) | Updates the named run variables or entity attributes. | Patient outcomes |
| Patient outcomes | Data collection | Output file (.csv): ed-shifts-year-5-outcomes.csv<br>Columns: Arrived<br>Acuity<br>Ambulance<br>UrgentReady<br>DoctorFirst<br>DoctorWait<br>LOS<br>Discharged<br>ExternalTransfer<br>WardTransfer<br>Deteriorations<br>NursingRounds<br>BloodStart<br>BloodEnd<br>LabReady<br>EscortStart<br>EscortEnd<br>ScanStart<br>ScanEnd<br>AnalysisStart<br>ResourceUtilization("Doctors by shift") &#124; Doctors utilization to date &#124; % &#124; 6<br>ResourceUtilization("Doctors by shift", 18) &#124; Doctors 18h utilization to date &#124; % &#124; 6<br>ResourceUtilization("General nurses by shift") &#124; General nurses utilization to date &#124; % &#124; 6<br>ResourceUtilization("General nurses by shift", 18) &#124; General nurses 18h utilization to date &#124; % &#124; 6<br>EntryQueueClock<br>ResultWaitStart<br>EDQueueWait<br>EDSystemWait<br>Repeats to record: all<br>CSV style: standard<br>hourlyArrival: Arrived<br>hourlyWait: EDSystemWait<br>completedVisit: yes<br>visitFirstContact: DoctorFirst<br>visitWaitDescription: Waiting includes resource queues after ED arrival and the remaining wait for diagnostic results. Travel, active care and time spent boarding in a bed are excluded. | Captures visit-level outcomes and wait measures at completed departures.<br>Relief changes Output file (.csv). | Leave ED |
| Leave ED | Dispose | Count as: output | Counts completed ED departures for the scenario. | — |
| Dedicated triage nurses, 24 hours | Resource | Capacity: 2 | Provides shared capacity or scheduled staffing to requesting blocks. | — |

## Chair, standing overflow and wait accounting

| Block | Type | Inputs as shipped | Read what it does | Next block(s) |
| --- | --- | --- | --- | --- |
| External waiting chairs (14) | Resource | Capacity: 14 | Provides shared capacity or scheduled staffing to requesting blocks. | — |
| Internal waiting chairs (70) | Resource | Capacity: 70 | Provides shared capacity or scheduled staffing to requesting blocks. | — |
| External standing overflow count | Resource | Capacity: 10000 | Provides shared capacity or scheduled staffing to requesting blocks. | — |
| Internal standing overflow count | Resource | Capacity: 10000 | Provides shared capacity or scheduled staffing to requesting blocks. | — |
| Offer external triage chair | Try Seize | Resource: External waiting chairs (14) | Attempts to obtain capacity immediately and records the result.<br>Fitted changes units. | External triage seating available, External triage standing overflow |
| External triage seating available | Assign | Assignments: ChairSeated = 1 | Updates the named run variables or entity attributes. | Enter external triage wait |
| External triage standing overflow | Assign | Assignments: ChairSeated = 0 | Updates the named run variables or entity attributes. | Count external triage standing overflow |
| Count external triage standing overflow | Seize | Resource: External standing overflow count<br>priority: Acuity | Queues for and acquires the specified capacity.<br>Fitted changes units. | Enter external triage wait |
| Enter external triage wait | Data collection | Output file (.csv): ed-shifts-year-5-extentry.csv<br>Columns: Acuity<br>ChairSeated<br>Repeats to record: all<br>CSV style: standard | Records each passing part with its repeat, time and ID.<br>Relief changes Output file (.csv). | External waiting for triage position |
| Leave external triage wait | Data collection | Output file (.csv): ed-shifts-year-5-extexit.csv<br>Columns: Acuity<br>ChairSeated<br>Repeats to record: all<br>CSV style: standard | Records each passing part with its repeat, time and ID.<br>Relief changes Output file (.csv). | External triage chair held? |
| External triage chair held? | Decide | Condition: ChairSeated = 1 | Chooses the next branch using the configured condition. | Free external triage chair, Stop counting external triage standing overflow |
| Free external triage chair | Release | Resource: External waiting chairs (14) | Returns the specified capacity held by the entity.<br>Fitted changes units. | External waiting to triage |
| Stop counting external triage standing overflow | Release | Resource: External standing overflow count | Returns the specified capacity held by the entity.<br>Fitted changes units. | External waiting to triage |
| Offer internal first exam chair | Try Seize | Resource: Internal waiting chairs (70) | Attempts to obtain capacity immediately and records the result.<br>Fitted changes units. | Internal first exam seating available, Internal first exam standing overflow |
| Internal first exam seating available | Assign | Assignments: ChairSeated = 1 | Updates the named run variables or entity attributes. | Enter internal first exam wait |
| Internal first exam standing overflow | Assign | Assignments: ChairSeated = 0 | Updates the named run variables or entity attributes. | Count internal first exam standing overflow |
| Count internal first exam standing overflow | Seize | Resource: Internal standing overflow count<br>priority: Acuity | Queues for and acquires the specified capacity.<br>Fitted changes units. | Enter internal first exam wait |
| Enter internal first exam wait | Data collection | Output file (.csv): ed-shifts-year-5-exam_waitentry.csv<br>Columns: Acuity<br>ChairSeated<br>Repeats to record: all<br>CSV style: standard | Records each passing part with its repeat, time and ID.<br>Relief changes Output file (.csv). | Wait for exam room |
| Leave internal first exam wait | Data collection | Output file (.csv): ed-shifts-year-5-exam_waitexit.csv<br>Columns: Acuity<br>ChairSeated<br>Repeats to record: all<br>CSV style: standard | Records each passing part with its repeat, time and ID.<br>Relief changes Output file (.csv). | Internal first exam chair held? |
| Internal first exam chair held? | Decide | Condition: ChairSeated = 1 | Chooses the next branch using the configured condition. | Free internal first exam chair, Stop counting internal first exam standing overflow |
| Free internal first exam chair | Release | Resource: Internal waiting chairs (70) | Returns the specified capacity held by the entity.<br>Fitted changes units. | Waiting to examination |
| Stop counting internal first exam standing overflow | Release | Resource: Internal standing overflow count | Returns the specified capacity held by the entity.<br>Fitted changes units. | Waiting to examination |
| Offer internal diagnostic chair | Try Seize | Resource: Internal waiting chairs (70) | Attempts to obtain capacity immediately and records the result.<br>Fitted changes units. | Diagnostic seat available, Diagnostic standing overflow |
| Diagnostic seat available | Assign | Assignments: ChairSeated = 1 | Updates the named run variables or entity attributes. | Enter internal diagnostic wait |
| Diagnostic standing overflow | Assign | Assignments: ChairSeated = 0 | Updates the named run variables or entity attributes. | Count internal diagnostic standing overflow |
| Count internal diagnostic standing overflow | Seize | Resource: Internal standing overflow count<br>priority: Acuity | Queues for and acquires the specified capacity.<br>Fitted changes units. | Enter internal diagnostic wait |
| Enter internal diagnostic wait | Data collection | Output file (.csv): ed-shifts-year-5-diag_waitentry.csv<br>Columns: Acuity<br>ChairSeated<br>Repeats to record: all<br>CSV style: standard | Records each passing part with its repeat, time and ID.<br>Relief changes Output file (.csv). | Wait for lab and X-ray results |
| Leave internal diagnostic wait | Data collection | Output file (.csv): ed-shifts-year-5-diag_waitexit.csv<br>Columns: Acuity<br>ChairSeated<br>Repeats to record: all<br>CSV style: standard | Records each passing part with its repeat, time and ID.<br>Relief changes Output file (.csv). | Internal diagnostic chair held? |
| Internal diagnostic chair held? | Decide | Condition: ChairSeated = 1 | Chooses the next branch using the configured condition. | Free internal diagnostic chair, Stop counting internal diagnostic standing overflow |
| Free internal diagnostic chair | Release | Resource: Internal waiting chairs (70) | Returns the specified capacity held by the entity.<br>Fitted changes units. | Waiting to diagnosis room |
| Stop counting internal diagnostic standing overflow | Release | Resource: Internal standing overflow count | Returns the specified capacity held by the entity.<br>Fitted changes units. | Waiting to diagnosis room |
| Diagnosis to internal bed waiting | Route | Time: 35 s | Moves an entity to the next block after the configured travel time. | Offer internal admitted bed chair |
| Offer internal admitted bed chair | Try Seize | Resource: Internal waiting chairs (70) | Attempts to obtain capacity immediately and records the result.<br>Fitted changes units. | Internal admitted bed seating available, Internal admitted bed standing overflow |
| Internal admitted bed seating available | Assign | Assignments: ChairSeated = 1 | Updates the named run variables or entity attributes. | Enter internal admitted bed wait |
| Internal admitted bed standing overflow | Assign | Assignments: ChairSeated = 0 | Updates the named run variables or entity attributes. | Count internal admitted bed standing overflow |
| Count internal admitted bed standing overflow | Seize | Resource: Internal standing overflow count<br>priority: Acuity | Queues for and acquires the specified capacity.<br>Fitted changes units. | Enter internal admitted bed wait |
| Enter internal admitted bed wait | Data collection | Output file (.csv): ed-shifts-year-5-bed_waitentry.csv<br>Columns: Acuity<br>ChairSeated<br>Repeats to record: all<br>CSV style: standard | Records each passing part with its repeat, time and ID.<br>Relief changes Output file (.csv). | Admitted P3 waits for ED bed |
| Leave internal admitted bed wait | Data collection | Output file (.csv): ed-shifts-year-5-bed_waitexit.csv<br>Columns: Acuity<br>ChairSeated<br>Repeats to record: all<br>CSV style: standard | Records each passing part with its repeat, time and ID.<br>Relief changes Output file (.csv). | Internal admitted bed chair held? |
| Internal admitted bed chair held? | Decide | Condition: ChairSeated = 1 | Chooses the next branch using the configured condition. | Free internal admitted bed chair, Stop counting internal admitted bed standing overflow |
| Free internal admitted bed chair | Release | Resource: Internal waiting chairs (70) | Returns the specified capacity held by the entity.<br>Fitted changes units. | Internal waiting to ED bed |
| Stop counting internal admitted bed standing overflow | Release | Resource: Internal standing overflow count | Returns the specified capacity held by the entity.<br>Fitted changes units. | Internal waiting to ED bed |

