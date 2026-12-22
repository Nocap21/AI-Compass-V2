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
