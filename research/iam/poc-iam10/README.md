# POC-IAM10 · Runtime validation with Keycloak

[HTTP matrix](results/outcomes.md) · [Receipts](results/evidence.json) · [Run](../policy-lab/README.md)

**ตรวจทั้งผล HTTP และจำนวนครั้งที่เข้าถึงงานจริง** ตัวอย่าง reader กับบัญชีที่เพียงเข้าสู่ระบบได้ต้องเขียนไม่ได้ แม้ทั้งคู่จะมี token ที่ตรวจสอบได้

Twenty-two requests exercise two action policies with nine client-credentials tokens, the IAM08 authorization-code token and an absent token. A wrong audience or missing token must produce a Bearer challenge. A valid caller without the grant must be forbidden. A label named like a permission cannot substitute for the permission claim. Each successful call must reach the instrumented handler exactly once. Every denial must leave its counter at zero.

Two further requests target a deliberately weakened write route that only checks login. The expected write contract remains unchanged. Both calls must be flagged as excess. Three receipt controls cover a missing challenge, an effect on denial and a duplicate effect. A status other than 200, 401 or 403 is invalid evidence, because a server error does not show that access was denied.

The issuers only produce well-formed tokens, so their requests pass even when the API skips a signature check. [Token controls](../policy-lab/Controls.cs) send 27 locally created tokens to the same API. Two are valid, and each of the others changes one property of a valid token, such as its issuer, signing key, algorithm, type, expiry or a repeated claim.

[The API](Runtime.cs) uses ASP.NET Core authentication and authorization middleware with Keycloak-issued JWTs. The policies run in the API. This experiment does not exercise Keycloak Authorization Services, UMA or persisted business effects.
