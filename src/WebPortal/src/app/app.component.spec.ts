import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { AppComponent } from './app.component';
import {
  PORTAL_STORAGE_KEYS,
  authInterceptor,
} from './interceptors/auth.interceptor';
import { environment } from '../environments/environment';

function createJwt(payload: Record<string, unknown>): string {
  const encode = (obj: Record<string, unknown>) =>
    btoa(JSON.stringify(obj))
      .replace(/\+/g, '-')
      .replace(/\//g, '_')
      .replace(/=+$/, '');
  return `${encode({ alg: 'HS256', typ: 'JWT' })}.${encode(payload)}.signature`;
}

describe('AppComponent', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    sessionStorage.clear();
    localStorage.clear();

    await TestBed.configureTestingModule({
      imports: [AppComponent],
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
      ],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    sessionStorage.clear();
    localStorage.clear();
  });

  it('should create the app', () => {
    const fixture = TestBed.createComponent(AppComponent);
    const app = fixture.componentInstance;
    expect(app).toBeTruthy();
  });

  it(`should have the 'Legal Platform Admin Portal' title`, () => {
    const fixture = TestBed.createComponent(AppComponent);
    const app = fixture.componentInstance;
    expect(app.title).toEqual('Legal Platform Admin Portal');
  });

  it('should render brand and Sign In form', () => {
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.textContent).toContain('LEGALPLATFORM');
    expect(compiled.textContent).toContain('Admin Console Sign In');
    expect(compiled.textContent).toContain('Sign In');
  });

  it('should login without auto-registering on failure', () => {
    const fixture = TestBed.createComponent(AppComponent);
    const app = fixture.componentInstance;
    fixture.detectChanges();

    app.emailInput = 'user@firm.com';
    app.passwordInput = 'wrongpass';
    app.login();

    const loginReq = httpMock.expectOne(
      `${environment.gatewayUrl}/api/v1/identity/login`
    );
    expect(loginReq.request.method).toBe('POST');
    expect(loginReq.request.headers.has('Authorization')).toBeFalse();
    loginReq.flush(
      { message: 'Invalid credentials' },
      { status: 401, statusText: 'Unauthorized' }
    );

    expect(app.isAuthenticated).toBeFalse();
    expect(app.errorMsg).toContain('Unauthorized');
  });

  it('should extract role and tenant from JWT on login and clear expired token on init', () => {
    const futureExp = Math.floor(Date.now() / 1000) + 3600;
    const tenantId = '11111111-1111-1111-1111-111111111111';
    const token = createJwt({
      nameid: '22222222-2222-2222-2222-222222222222',
      email: 'officer@firm.com',
      role: ['ComplianceOfficer', 'User'],
      organizationId: tenantId,
      exp: futureExp,
    });

    const fixture = TestBed.createComponent(AppComponent);
    const app = fixture.componentInstance;
    fixture.detectChanges();

    app.emailInput = 'officer@firm.com';
    app.passwordInput = 'SecurePass1!';
    app.login();

    const loginReq = httpMock.expectOne(
      `${environment.gatewayUrl}/api/v1/identity/login`
    );
    loginReq.flush({ accessToken: token, refreshToken: 'refresh-1' });

    expect(app.isAuthenticated).toBeTrue();
    expect(app.userRole).toBe('ComplianceOfficer, User');
    expect(app.userTenantId).toBe(tenantId);
    expect(sessionStorage.getItem(PORTAL_STORAGE_KEYS.accessToken)).toBe(token);

    const dashboardReq = httpMock.expectOne(
      `${environment.gatewayUrl}/api/v1/reports/dashboard`
    );
    expect(dashboardReq.request.headers.get('Authorization')).toBe(
      `Bearer ${token}`
    );
    dashboardReq.flush({
      workflowsAssigned: 5,
      workflowsCompleted: 3,
      completionRate: 60,
      lastUpdated: new Date().toISOString(),
    });

    // Verify expired token without refresh token clears portal keys on init
    sessionStorage.clear();
    const expiredToken = createJwt({
      email: 'expired@firm.com',
      role: 'SystemAdmin',
      exp: Math.floor(Date.now() / 1000) - 60,
    });
    sessionStorage.setItem(PORTAL_STORAGE_KEYS.accessToken, expiredToken);

    const expiredFixture = TestBed.createComponent(AppComponent);
    expiredFixture.detectChanges();
    expect(expiredFixture.componentInstance.isAuthenticated).toBeFalse();
    expect(
      sessionStorage.getItem(PORTAL_STORAGE_KEYS.accessToken)
    ).toBeNull();
  });

  it('should coalesce concurrent 401s into a single refresh request', () => {
    const expiredToken = createJwt({
      email: 'admin@firm.com',
      role: 'SystemAdmin',
      organizationId: '11111111-1111-1111-1111-111111111111',
      exp: Math.floor(Date.now() / 1000) + 600,
    });
    const refreshedToken = createJwt({
      email: 'admin@firm.com',
      role: 'SystemAdmin',
      organizationId: '11111111-1111-1111-1111-111111111111',
      exp: Math.floor(Date.now() / 1000) + 3600,
    });

    sessionStorage.setItem(PORTAL_STORAGE_KEYS.accessToken, expiredToken);
    sessionStorage.setItem(PORTAL_STORAGE_KEYS.refreshToken, 'refresh-old');
    sessionStorage.setItem(PORTAL_STORAGE_KEYS.userEmail, 'admin@firm.com');

    const fixture = TestBed.createComponent(AppComponent);
    const app = fixture.componentInstance;
    fixture.detectChanges();

    // Dashboard load fired from ngOnInit + trigger a concurrent search
    app.searchQuery = 'contract';
    app.runSearch();

    const dashReq = httpMock.expectOne(
      `${environment.gatewayUrl}/api/v1/reports/dashboard`
    );
    const searchReq = httpMock.expectOne(
      `${environment.gatewayUrl}/api/v1/search?q=contract`
    );

    dashReq.flush(null, { status: 401, statusText: 'Unauthorized' });
    searchReq.flush(null, { status: 401, statusText: 'Unauthorized' });

    const refreshReq = httpMock.expectOne(
      `${environment.gatewayUrl}/api/v1/identity/refresh`
    );
    refreshReq.flush({
      accessToken: refreshedToken,
      refreshToken: 'refresh-new',
    });

    const retryDash = httpMock.expectOne(
      `${environment.gatewayUrl}/api/v1/reports/dashboard`
    );
    const retrySearch = httpMock.expectOne(
      `${environment.gatewayUrl}/api/v1/search?q=contract`
    );
    expect(retryDash.request.headers.get('Authorization')).toBe(
      `Bearer ${refreshedToken}`
    );
    expect(retrySearch.request.headers.get('Authorization')).toBe(
      `Bearer ${refreshedToken}`
    );

    retryDash.flush({
      workflowsAssigned: 1,
      workflowsCompleted: 1,
      completionRate: 100,
    });
    retrySearch.flush([]);
  });
});
