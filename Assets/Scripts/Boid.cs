using Unity.Mathematics;
using UnityEngine;


public class Boid : MonoBehaviour
{
    Rigidbody2D body;
    public float torqueStrength;
    public float thrustStrength;
    public float OrientationAngle;
    public bool test;
    public float AngularVelocity;
    public float setAngle;
    public GameObject target;
    public GameObject targetBase;
    public LineController line;
    public GameObject lineBase;
    public Vector2 targetVector;
    public int vectorScaler;
    public float angleError;
    public float thrustError;
    public float maxDistanceError;
    public float velocityError;
    public float flipTime;
    public Vector2 esitmatedTransformation;
    private Vector2 lastVector;
    public float angularVelocityError;
    public BoidMode mode = BoidMode.Setpoint;
    public bool DrawRays;
    public bool DrawTarget;
    public float maxAngularVelocity;
    public float setVelocity;
    


    // Start is called before the first frame update
    void Start()
    {
        // thrustStrength = 1 + UnityEngine.Random.value * 20;
        gameObject.SetActive(true);
        body = GetComponent<Rigidbody2D>();
        target = Object.Instantiate(targetBase);
        GameObject personalLine = Object.Instantiate(lineBase);
        line = personalLine.GetComponent<LineController>();


    }   

    // Update is called once per frame
    void Update()
    {
        OrientationAngle = Orientation() % 360;
        float h = Input.GetAxis("Horizontal");
        float v = Input.GetAxis("Vertical");
       


        screenWrap();
        
        if(DrawTarget){
            target.SetActive(true);
            target.transform.position = body.position + targetVector;
            line.setLine(body.position, target.transform.position);
        }

        if(mode == BoidMode.Setpoint){ 
            line.setLine(body.position, target.transform.position);
            targetVector = target.transform.position - body.transform.position;
        }
        
        if(mode == BoidMode.Setpoint && Input.GetMouseButtonDown(0)){
            test = true;
            target.SetActive(true);
            line.setActive();
            Vector2 setPoint = new Vector2(Input.mousePosition.x, Input.mousePosition.y);
            setPoint = Camera.main.ScreenToWorldPoint(setPoint);
            target.transform.position = setPoint;
        }
        if(mode == BoidMode.Velocity){
            Vector2 setPoint = new Vector2(Input.mousePosition.x, Input.mousePosition.y);
            setPoint = Camera.main.ScreenToWorldPoint(setPoint);
            targetVector = setPoint - body.position;
        }


        if(Input.GetKey(KeyCode.LeftShift)){
            stopRotation();
        }

    }
    void FixedUpdate()
    {
        AngularVelocity = body.angularVelocity;
        
        if(mode == BoidMode.Setpoint || mode == BoidMode.Flock)
            moveToSetPoint();
        else if(mode == BoidMode.Velocity)
            adjustToTargetVector(setVelocity);
    }

    float OrientationRadians()
    {
        return (body.rotation + 90) * Mathf.Deg2Rad;
    }
    float Orientation()
    {
        return (body.rotation + 90);
    }
    public Vector2 getPosition(){
        return body.position;
    }
    void TurnToVector(Vector2 desiredVector){

        float deltaAngle = -Vector2.SignedAngle(desiredVector, ThrustUnitVector());

        float stopTime = estimatedAngularBreakTime();
        float estimatedDeltaAngle = estimatedAngularBreakRotation(stopTime);
        int direction = (int)math.sign(deltaAngle);
        angularVelocityError = torqueStrength * Time.fixedDeltaTime;
        float appliedForce;
        float deltaDeltaAngle = Mathf.DeltaAngle(deltaAngle, estimatedDeltaAngle);

        if(math.sign(deltaAngle) != math.sign(estimatedDeltaAngle)){
            Debug.Log(string.Format("deltaAngle: {0}\n estimatedDeltaAngle: {1}",deltaAngle, estimatedDeltaAngle));
        }

        if(math.abs(body.angularVelocity) > maxAngularVelocity){
            stopRotationManual();
        }
        else if( math.sign(deltaDeltaAngle - direction*angleError) != direction){
            appliedForce = direction * torqueStrength * Mathf.Deg2Rad;
            body.AddTorque(appliedForce, ForceMode2D.Force);
        }
        else if(body.angularVelocity > angularVelocityError || body.angularVelocity < -angularVelocityError){
            appliedForce = -direction * torqueStrength * Mathf.Deg2Rad;
            body.AddTorque(appliedForce, ForceMode2D.Force);
        }
        else{
            body.angularVelocity = 0;
            // TestTurnToAngle = false;
        }

    }
    
    void stopRotation(){
        body.angularVelocity = 0;
    }
    void stopRotationManual(){
        if(body.angularVelocity > angularVelocityError || body.angularVelocity < -angularVelocityError){
            float appliedForce = -math.sign(body.angularVelocity) * torqueStrength * Mathf.Deg2Rad;
            body.AddTorque(appliedForce, ForceMode2D.Force);
        }
    }
    Vector2 ThrustUnitVector(float addAngle = 0)
    {
        // get real rotation
        float angle = OrientationRadians() + addAngle;
        return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
    }
    void screenWrap(){
        var viewportPosition = Camera.main.WorldToViewportPoint(transform.position);
        Vector3 extents = Camera.main.ViewportToWorldPoint(new Vector3(1, 1, 0));
        var newPosition = transform.position;
        Vector2 velocity = body.linearVelocity;
        // Debug.DrawLine(new Vector3(0,0,0), transform.position, Color.green);

        if (viewportPosition.x >= 1 || viewportPosition.x <= 0)
        {
            newPosition.x += 2*extents.x * -Mathf.Sign(newPosition.x);
            // velocity.x = -body.velocity.x;
            // targetVector.x = -targetVector.x;
        }

        if (viewportPosition.y >= 1 || viewportPosition.y <= 0)
        {
            newPosition.y += 2*extents.y * -Mathf.Sign(newPosition.y);
            // velocity.y = -body.velocity.y;
            // targetVector.x = -targetVector.x;
        }
        // body.velocity = velocity;
        transform.position = newPosition;    
    }

    float estimatedAngularBreakTime(){
        return  math.abs(body.angularVelocity) / torqueStrength;
    }

    float estimatedAngularBreakRotation(float time){
        return time*((body.angularVelocity) + (.5f)*(torqueStrength)*(time));
    }

    // Assumes 0 starting angular velocity
    float estimatedTurnTime(float delta){
        float av = math.sqrt(2*torqueStrength*(math.abs(delta)/2));
        return 2*(av/torqueStrength);
    }
    float estimatedLinearBreakTime(){
        return math.abs(body.linearVelocity.magnitude) / thrustStrength;
    }
    // Includes time to rotatate to thrusting vector
    float estimatedLinearBreakTime(Vector2 vector){
        float turnTime = estimatedTurnTime(-Vector2.SignedAngle(vector, ThrustUnitVector()));
        return math.abs(body.linearVelocity.magnitude) / thrustStrength;
    }
    Vector2 estimatedLinerBreakDistance(float time){
        flipTime = estimatedTurnTime(180);
        float scalar = body.linearVelocity.magnitude*flipTime + time*(body.linearVelocity.magnitude - (.5f)*(thrustStrength)*(time));
        return body.linearVelocity.normalized*scalar;
    }


    void adjustToTargetVector(float vectorMag){
        Vector2 currentVector = body.linearVelocity;
        Vector2 thrustVector = ThrustUnitVector()*thrustStrength;   
        Vector2 scaledTargetVector = targetVector.normalized * vectorMag;
        Vector2 desiredVector = scaledTargetVector - currentVector;

        if(DrawRays){
            Debug.DrawRay(body.position, body.linearVelocity, Color.yellow);
            Debug.DrawRay(body.position, desiredVector, Color.green);
            Debug.DrawRay(body.position, scaledTargetVector, Color.blue);
        }
        if(desiredVector.magnitude > velocityError){
            TurnToVector(desiredVector);
            if(Vector2.Dot(desiredVector.normalized, thrustVector.normalized) > thrustError){
                    body.AddForce(thrustVector);
                    if(DrawRays){
                        Debug.DrawRay(body.position, thrustVector*vectorScaler, Color.red);
                    }
            }
        }
    }

    void moveToSetPoint(){
        // Debug.Log("Adjusting!");
        Vector2 currentVector = body.linearVelocity;
        // Vector2 desiredThrust = (targetVector - currentVector).normalized;
        Vector2 thrustVector = ThrustUnitVector()*thrustStrength;        
        Vector2 adjustedTargetVector = targetVector;
        // - targetVector.normalized*maxDistanceError;
        //calculate time to stop
        float time = estimatedLinearBreakTime();
        esitmatedTransformation = estimatedLinerBreakDistance(time);
        float estimatedError = (targetVector - esitmatedTransformation).magnitude;
        Vector2 desiredThrust = -(esitmatedTransformation - adjustedTargetVector);
        Vector2 desiredThrustDirection = desiredThrust.normalized;

        if(DrawRays){
            Debug.DrawRay(body.position, body.linearVelocity, Color.yellow);
            Debug.DrawRay(body.position, esitmatedTransformation, Color.blue);
            Debug.DrawRay(body.position + targetVector, desiredThrust * vectorScaler, Color.green);
        }
        

        if(targetVector.magnitude > maxDistanceError){
            TurnToVector(desiredThrust);
            lastVector = thrustVector;
            if(Vector2.Dot(desiredThrustDirection, thrustVector.normalized) > thrustError){
                body.AddForce(thrustVector);
                if(DrawRays){
                    Debug.DrawRay(body.position, thrustVector*vectorScaler, Color.red);
                }
            }
        }
        else if(targetVector.magnitude < maxDistanceError && body.linearVelocity.magnitude > 0){
            TurnToVector(-body.linearVelocity);
            desiredThrustDirection = -body.linearVelocity.normalized;
            if(Vector2.Dot(desiredThrustDirection, thrustVector.normalized) > thrustError){
                thrustVector = math.min(thrustStrength, body.linearVelocity.magnitude) * ThrustUnitVector();
                body.AddForce(thrustVector);
                if(DrawRays){
                    Debug.DrawRay(body.position, thrustVector*vectorScaler, new Color(255, 127, 0, 1));
                }
            }
        }
        else{
            stopRotationManual();
        }
    }
    // Converts angle to bounds -180 to 180
    float boundAngle(float angle){
        angle = angle % 360;
        angle = (angle + 360) % 360;
        return angle > 180 ? angle -= 360 : angle;
    }

    public void setMode(BoidMode m){
        mode = m;
    }
    public void setTargetVector(Vector2 newTarget){
        targetVector = newTarget;
    }
    public void drawRay(Vector2 direction, Color c){
        Debug.DrawRay(body.position, direction, c);
        
    }

}
public enum BoidMode{
        Setpoint,
        Velocity,
        Flock

    }
