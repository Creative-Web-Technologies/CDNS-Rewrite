import { Navigate } from 'react-router-dom';

// Nothing links here. Codes are entered on the sign-in and signup pages.
export default function OtpVerificationPage() {
  return <Navigate to="/login" replace />;
}
