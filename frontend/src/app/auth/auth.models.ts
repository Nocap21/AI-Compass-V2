export interface LoginRequest {
  email: string;
  password: string;
}

export interface RegisterRequest {
  fullName: string;
  email: string;
  password: string;
}

export interface AuthenticatedUser {
  id: string;
  email: string;
  roles: string[];
  fullName?: string;
}

export interface LoginResponse {
  accessToken: string;
  expiresIn: number;
  user: {
    id: string;
    fullName: string;
    email: string;
    roles: string[];
  };
}

export interface CurrentUserResponse {
  userId: string;
  email: string;
  roles: string[];
}

export interface RegistrationAcceptedResponse {
  message: string;
}

export interface CsrfTokenResponse {
  requestToken: string;
}

export interface ValidationProblemResponse {
  errors?: Record<string, string[]>;
}

export interface ConfirmEmailRequest {
  userId: string;
  token: string;
}

export interface ConfirmEmailResponse {
  message: string;
}

export interface ResendConfirmationRequest {
  email: string;
}

export interface ForgotPasswordRequest {
  email: string;
}

export interface ResetPasswordRequest {
  userId: string;
  token: string;
  newPassword: string;
}

export interface ResetPasswordResponse {
  message: string;
}
