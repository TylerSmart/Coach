import { HttpErrorResponse } from '@angular/common/http';
import { apiErrorMessage } from './api-error';

describe('apiErrorMessage', () => {
  it('prefers specific field validation errors over the generic request key', () => {
    const error = new HttpErrorResponse({
      status: 400,
      error: {
        title: 'One or more validation errors occurred.',
        errors: {
          request: ['The request field is required.'],
          '$.bufferMinutes': ['BufferMinutes must be between 0 and 60.'],
        },
      },
    });

    expect(apiErrorMessage(error, 'Fallback')).toBe('BufferMinutes must be between 0 and 60.');
  });

  it('falls back to detail, then title, then fallback', () => {
    expect(
      apiErrorMessage(
        new HttpErrorResponse({
          status: 400,
          error: { detail: 'Detailed reason', title: 'Bad Request' },
        }),
        'Fallback',
      ),
    ).toBe('Detailed reason');

    expect(
      apiErrorMessage(
        new HttpErrorResponse({
          status: 400,
          error: { title: 'One or more validation errors occurred.' },
        }),
        'Fallback',
      ),
    ).toBe('One or more validation errors occurred.');

    expect(apiErrorMessage(new Error('network'), 'Fallback')).toBe('Fallback');
  });
});
